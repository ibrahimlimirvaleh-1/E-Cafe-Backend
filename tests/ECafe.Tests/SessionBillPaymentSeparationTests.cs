using ECafe.Application.Mappings;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using Xunit;
using StatusType = ECafe.Domain.Enums.StatusType;

namespace ECafe.Tests;

public sealed class SessionBillPaymentSeparationTests
{
    [Theory]
    [InlineData("100", "0", "110", true, false)]
    [InlineData("0", "100", null, false, true)]
    [InlineData("30", "70", "50", true, true)]
    public async Task ValidPhysicalReceiptCancelsOnlyAnUnfundedLegacySimulation(string cash, string pos,
        string? received, bool cashConfirmed, bool posConfirmed)
    {
        await using var f = await ManualSettlementFixture.CreateAsync();
        var legacy = LegacyTestBillPaymentFixture.Create(1, 1, 100);
        f.Db.Payments.Add(legacy);
        await f.Db.SaveChangesAsync();
        var context = await f.Service.ContextAsync(1, default);
        Assert.True(context.CanRecord);
        Assert.Equal("100.00", context.RemainingAmount);
        Assert.Equal("0.00", context.PaidAmount);
        Assert.Empty(context.Payments);
        var session = await f.Db.TableSessions.SingleAsync();
        var read = SessionBillMapper.Map(session, new(true, true, "Simulation", ""), false);
        Assert.Equal("Pending", read.LatestPayment?.Status);
        Assert.False(read.CanPay);
        Assert.False(read.CanClose);
        Assert.Equal(ProviderOperationStatus.Pending, legacy.ProviderStatus);

        var request = new ECafe.Application.DTOs.Payment.RecordManualPaymentRequest(Guid.NewGuid(),
            context.BillFingerprint, context.RemainingAmount, cash, pos, received, cashConfirmed, posConfirmed);
        var receipt = await f.Service.RecordAsync(1, request, default);
        Assert.Equal("100.00", receipt.RecordedAmount);
        Assert.Equal("0.00", receipt.RemainingAmount);
        Assert.Equal(receipt.PaymentIds, (await f.Service.RecordAsync(1, request, default)).PaymentIds);
        Assert.Equal(ProviderOperationStatus.Cancelled, legacy.ProviderStatus);
        Assert.Null(legacy.PaidAt);
        Assert.False(TableSessionBillingPolicy.ApplyPayment(session, legacy, ProviderOperationStatus.Succeeded, DateTime.UtcNow));
        Assert.Null(session.ClosedAt);
        var settled = SessionBillMapper.Map(session, new(true, true, "Simulation", ""), false);
        Assert.Equal("Cancelled", settled.LatestPayment?.Status);
        Assert.True(settled.CanClose);
        Assert.False(settled.CanPay);
        Assert.Equal(100m, TableSessionBillingPolicy.EnsureCanClose(session).PaidAmount);
    }

    [Theory]
    [InlineData("real")]
    [InlineData("unknown-test-provider")]
    [InlineData("uncertain-result")]
    [InlineData("refund-review")]
    public async Task AmbiguousOrRealPendingPaymentStillBlocksPhysicalSettlement(string kind)
    {
        await using var f = await ManualSettlementFixture.CreateAsync();
        var legacy = LegacyTestBillPaymentFixture.Create(1, 1, 100);
        var blocking = LegacyTestBillPaymentFixture.Create(1, 1, 100);
        switch (kind)
        {
            case "real": blocking.IsTest = false; break;
            case "unknown-test-provider": blocking.ProviderName = "other"; break;
            case "uncertain-result": blocking.ProviderStatus = ProviderOperationStatus.Succeeded; break;
            case "refund-review": blocking.RequiresRefund = true; break;
        }
        f.Db.Payments.AddRange(legacy, blocking);
        await f.Db.SaveChangesAsync();
        var context = await f.Service.ContextAsync(1, default);
        Assert.False(context.CanRecord);
        await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.RecordAsync(1,
            new(Guid.NewGuid(), context.BillFingerprint, context.RemainingAmount, "100", "0", "100", true, false), default));
        var session = await f.Db.TableSessions.SingleAsync();
        Assert.Equal(kind == "refund-review" ? ErrorCode.SessionBillInvalid : ErrorCode.SessionBillPaymentPending,
            Assert.Throws<BusinessRuleException>(() => TableSessionBillingPolicy.EnsureCanClose(session)).Code);
        Assert.Equal(ProviderOperationStatus.Pending, legacy.ProviderStatus);
        Assert.All(await f.Db.Payments.ToListAsync(), payment => Assert.False(payment.IsManual));
    }

    [Fact]
    public async Task CashAndPosRemainInBillTotalsWithoutBecomingAnOnlinePayment()
    {
        await using var f = await ManualSettlementFixture.CreateAsync();
        var context = await f.Service.ContextAsync(1, default);
        await f.Service.RecordAsync(1, new(Guid.NewGuid(), context.BillFingerprint, context.RemainingAmount,
            "30", "70", "50", true, true), default);
        var session = await f.Db.TableSessions.SingleAsync();
        var bill = SessionBillMapper.Map(session, new(true, true, "Simulation", ""), false);
        Assert.Null(bill.LatestPayment);
        Assert.Equal(100m, bill.PaidAmount);
        Assert.Equal(0m, bill.RemainingAmount);
        Assert.True(bill.CanClose);
        Assert.False(bill.CanPay);
        Assert.False(SessionBillMapper.Map(session, new(true, true, "Simulation", ""), true).CanClose);
        Assert.Equal(2, (await f.Service.ContextAsync(1, default)).Payments.Count);
    }

    [Fact]
    public async Task PhysicalPartialPaymentKeepsRealCheckoutEligibilityAndBlocksSimulation()
    {
        await using var f = await ManualSettlementFixture.CreateAsync();
        var context = await f.Service.ContextAsync(1, default);
        await f.Service.RecordAsync(1, new(Guid.NewGuid(), context.BillFingerprint, context.RemainingAmount,
            "30", "0", "50", true, false), default);
        var session = await f.Db.TableSessions.SingleAsync();
        var real = SessionBillMapper.Map(session, new(true, false, "Real", ""), false);
        Assert.Null(real.LatestPayment);
        Assert.Equal(30m, real.PaidAmount);
        Assert.Equal(70m, real.RemainingAmount);
        Assert.True(real.CanPay);
        Assert.False(real.CanClose);
        Assert.False(SessionBillMapper.Map(session, new(true, true, "Simulation", ""), false).CanPay);
    }

    [Theory]
    [InlineData(PaymentStatus.Pending, false)]
    [InlineData(PaymentStatus.Paid, false)]
    [InlineData(PaymentStatus.Failed, false)]
    [InlineData(PaymentStatus.Cancelled, false)]
    [InlineData(PaymentStatus.Paid, true)]
    public async Task NewerManualRowsDoNotReplaceProviderRecoveryOrReview(PaymentStatus status, bool requiresRefund)
    {
        await using var f = await ManualSettlementFixture.CreateAsync();
        var context = await f.Service.ContextAsync(1, default);
        await f.Service.RecordAsync(1, new(Guid.NewGuid(), context.BillFingerprint, context.RemainingAmount,
            "30", "0", "50", true, false), default);
        var session = await f.Db.TableSessions.SingleAsync();
        // Sintetik tarixi provayder qeydi daha yeni fiziki qəbzdən aşağı ID saxlayır; DB yazısı edilmir.
        session.Payments.Add(new Payment { Id = 0, TableSessionId = 1, RestaurantId = 1,
            Amount = 20, CurrencyCode = "AZN", ProviderName = "test-provider", ProviderRef = "private-reference",
            PaymentStatusId = StatusIds.Build(StatusType.PaymentStatus, (int)status), RequiresRefund = requiresRefund,
            PaidAt = status == PaymentStatus.Paid ? DateTime.UtcNow : null });
        session.Payments.Add(new Payment { Id = 999, TableSessionId = 1, RestaurantId = 1, IsDeleted = true });
        var bill = SessionBillMapper.Map(session, new(true, false, "Real", ""), false);
        Assert.NotNull(bill.LatestPayment);
        Assert.Equal(0, bill.LatestPayment.Id);
        Assert.Equal(20m, bill.LatestPayment.Amount);
        Assert.Equal(StatusIds.Build(StatusType.PaymentStatus, (int)status), bill.LatestPayment.StatusId);
        Assert.Equal(requiresRefund, bill.LatestPayment.RequiresRefund);
    }
}
