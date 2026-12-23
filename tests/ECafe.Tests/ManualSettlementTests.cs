using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Payment;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using ECafe.Shared.Http;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class ManualSettlementTests
{
    [Fact]
    public async Task CashThenPosKeepsSeparatePaymentsAndDoesNotCloseTable()
    {
        await using var f = await ManualSettlementFixture.CreateAsync();
        var first = await f.Service.ContextAsync(1, default);
        var request = Cash(first);
        var cash = await f.Service.RecordAsync(1, request, default);
        Assert.Equal("20.00", cash.ChangeAmount);
        Assert.Equal("70.00", cash.RemainingAmount);
        Assert.Equal("30.00", cash.RecordedAmount);
        var next = await f.Service.ContextAsync(1, default);
        var pos = await f.Service.RecordAsync(1, new(Guid.NewGuid(), next.BillFingerprint, next.RemainingAmount, "0", "70", null, false, true), default);
        Assert.Equal("0.00", pos.RemainingAmount);
        Assert.Equal(2, await f.Db.Payments.CountAsync());
        Assert.All(await f.Db.Payments.ToListAsync(), row => { Assert.Null(row.ProviderName); Assert.Null(row.ProviderRef); Assert.False(row.IsTest); });
        var session = await f.Db.TableSessions.SingleAsync();
        Assert.Null(session.ClosedAt);
        Assert.Equal(StatusIds.TableSession(TableSessionStatus.Open), session.StatusId);
        TableSessionBillingPolicy.EnsureCanClose(session);
    }

    [Fact]
    public async Task ReplayAndReloadLookupReturnHistoricalReceiptNotCurrentDebt()
    {
        await using var f = await ManualSettlementFixture.CreateAsync();
        var request = Cash(await f.Service.ContextAsync(1, default));
        var first = await f.Service.RecordAsync(1, request, default);
        var current = await f.Service.ContextAsync(1, default);
        await f.Service.RecordAsync(1, new(Guid.NewGuid(), current.BillFingerprint, current.RemainingAmount, "0", "70", null, false, true), default);
        var replay = await f.Service.RecordAsync(1, request, default);
        var lookup = await f.Service.ByRequestAsync(1, request.RequestId, default);
        Assert.Equal(first.RequestId, replay.RequestId);
        Assert.Equal("70.00", replay.RemainingAmount);
        Assert.Equal("70.00", lookup.RemainingAmount);
        Assert.Equal("0.00", (await f.Service.ContextAsync(1, default)).RemainingAmount);
        Assert.Equal(2, await f.Db.Payments.CountAsync());
        Assert.Equal(2, await f.Db.ManualSettlementOperations.CountAsync());
    }

    [Fact]
    public async Task ChangedBodyAndDifferentKeyWithOldBalanceCannotDoubleRecord()
    {
        await using var f = await ManualSettlementFixture.CreateAsync();
        var request = Cash(await f.Service.ContextAsync(1, default));
        await f.Service.RecordAsync(1, request, default);
        Assert.Equal(ErrorCode.ManualPaymentRequestConflict, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
            f.Service.RecordAsync(1, request with { CashAmount = "31" }, default))).Code);
        Assert.Equal(ErrorCode.ManualPaymentChanged, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
            f.Service.RecordAsync(1, request with { RequestId = Guid.NewGuid() }, default))).Code);
        Assert.Single(await f.Db.Payments.ToListAsync());
    }

    [Theory]
    [InlineData(1, RoleCode.Customer)]
    [InlineData(4, RoleCode.Owner)]
    [InlineData(5, RoleCode.SuperAdmin)]
    [InlineData(6, RoleCode.Kitchen)]
    public async Task NoNewWriteOrReadGrantForOtherRoles(int id, RoleCode role)
    {
        await using var f = await ManualSettlementFixture.CreateAsync();
        var request = Cash(await f.Service.ContextAsync(1, default));
        f.Actor(id, role);
        await Assert.ThrowsAnyAsync<Exception>(() => f.Service.ContextAsync(1, default));
        await Assert.ThrowsAnyAsync<Exception>(() => f.Service.RecordAsync(1, request, default));
        Assert.Empty(await f.Db.Payments.ToListAsync());
    }

    [Fact]
    public async Task RevocationWhileWaitingForTableLockPreventsWrite()
    {
        await using var f = await ManualSettlementFixture.CreateAsync();
        var request = Cash(await f.Service.ContextAsync(1, default));
        f.BeforeTableLock = async () =>
        {
            (await f.Db.UserRestaurants.SingleAsync(row => row.UserId == 2)).IsActive = false;
            await f.Db.SaveChangesAsync();
        };
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.RecordAsync(1, request, default));
        Assert.Empty(await f.Db.Payments.ToListAsync());
    }

    [Fact]
    public async Task ManagerCanRecordButCannotReadAnotherAuthorsUuid()
    {
        await using var f = await ManualSettlementFixture.CreateAsync();
        var request = Cash(await f.Service.ContextAsync(1, default));
        await f.Service.RecordAsync(1, request, default);
        f.Actor(3, RoleCode.Manager);
        Assert.Single((await f.Service.ContextAsync(1, default)).Payments);
        Assert.Equal(ErrorCode.ManualPaymentRequestNotFound, (await Assert.ThrowsAsync<NotFoundException>(() =>
            f.Service.ByRequestAsync(1, request.RequestId, default))).Code);
    }

    [Fact]
    public async Task RecordedPaymentAndReceiptAreImmutable()
    {
        await using var f = await ManualSettlementFixture.CreateAsync();
        await f.Service.RecordAsync(1, Cash(await f.Service.ContextAsync(1, default)), default);
        (await f.Db.Payments.SingleAsync()).Amount = 1;
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Db.SaveChangesAsync());
        f.Db.ChangeTracker.Clear();
        (await f.Db.ManualSettlementOperations.SingleAsync()).Result = "{}";
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task WrongSelectedProfileAndMissingLivePermissionCannotRecord()
    {
        await using var f = await ManualSettlementFixture.CreateAsync();
        var request = Cash(await f.Service.ContextAsync(1, default));
        f.Http.Request.Headers[RequestHeaderNames.ActiveRoleId] = "3";
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.RecordAsync(1, request, default));
        f.Http.Request.Headers[RequestHeaderNames.ActiveRoleId] = "4";
        (await f.Db.Permissions.SingleAsync(row => row.Id == (int)PermissionCode.ManagePayments)).IsDeleted = true;
        await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.RecordAsync(1, request, default));
        Assert.Empty(await f.Db.Payments.ToListAsync());
    }

    [Fact]
    public async Task MissingOrExpiredDeviceSessionCannotReadOrWrite()
    {
        await using var f = await ManualSettlementFixture.CreateAsync();
        var request = Cash(await f.Service.ContextAsync(1, default));
        f.Sessions.Setup(row => row.HasActiveUserSessionAsync(Moq.It.IsAny<int>(), "device", Moq.It.IsAny<DateTime>())).ReturnsAsync(false);
        await Assert.ThrowsAsync<UnauthorizedException>(() => f.Service.ContextAsync(1, default));
        await Assert.ThrowsAsync<UnauthorizedException>(() => f.Service.RecordAsync(1, request, default));
        Assert.Empty(await f.Db.Payments.ToListAsync());
    }

    [Fact]
    public async Task SimulationFundsCannotBeMixedWithPhysicalCash()
    {
        await using var f = await ManualSettlementFixture.CreateAsync();
        f.Db.Payments.Add(new ECafe.Domain.Entities.Payment { Id = 9, TableSessionId = 1, RestaurantId = 1, Amount = 30,
            BillFingerprint = (await f.Service.ContextAsync(1, default)).BillFingerprint, IsTest = true, ProviderName = "simulation", ProviderRef = "test",
            PaidAt = DateTime.UtcNow, PaymentStatusId = StatusIds.Build(ECafe.Domain.Enums.StatusType.PaymentStatus, (int)PaymentStatus.Paid),
            PaymentMethodId = StatusIds.Build(ECafe.Domain.Enums.StatusType.PaymentMethod, (int)PaymentMethod.Online) });
        await f.Db.SaveChangesAsync();
        var context = await f.Service.ContextAsync(1, default);
        Assert.False(context.CanRecord);
        Assert.Equal(ErrorCode.SessionBillInvalid, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
            f.Service.RecordAsync(1, Cash(context), default))).Code);
        Assert.Single(await f.Db.Payments.ToListAsync());
    }

    [Fact]
    public async Task PhysicalPartialReceiptDoesNotOfferSimulationCheckout()
    {
        await using var f = await ManualSettlementFixture.CreateAsync();
        await f.Service.RecordAsync(1, Cash(await f.Service.ContextAsync(1, default)), default);
        var session = await f.Db.TableSessions.SingleAsync();
        Assert.False(ECafe.Application.Mappings.SessionBillMapper.Map(session, new(true, true, "Simulation", ""), false).CanPay);
        Assert.True((await f.Service.ContextAsync(1, default)).CanRecord);
    }

    [Fact]
    public async Task CrossRestaurantTableBindingCannotReceivePhysicalPayment()
    {
        await using var f = await ManualSettlementFixture.CreateAsync();
        var request = Cash(await f.Service.ContextAsync(1, default));
        f.Db.Restaurants.Add(new ECafe.Domain.Entities.Restaurant { Id = 2, Name = "Other", Phone = "2", Location = "Baku", IsActive = true });
        (await f.Db.Tables.SingleAsync()).RestaurantId = 2;
        await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.RecordAsync(1, request, default));
        Assert.Empty(await f.Db.Payments.ToListAsync());
    }

    /// <summary>Serverdən oxunmuş cari hesaba yalnız təsdiqlənmiş 30 AZN nağd qəbul cəhdi qurur.</summary>
    private static RecordManualPaymentRequest Cash(ManualPaymentContext context)
        => new(Guid.NewGuid(), context.BillFingerprint, context.RemainingAmount, "30", "0", "50", true, false);
}
