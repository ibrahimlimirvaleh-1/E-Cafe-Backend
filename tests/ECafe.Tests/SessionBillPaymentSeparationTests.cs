using ECafe.Application.Mappings;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Xunit;
using StatusType = ECafe.Domain.Enums.StatusType;

namespace ECafe.Tests;

public sealed class SessionBillPaymentSeparationTests
{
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
