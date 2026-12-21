using System.Text.Json;
using ECafe.Application.Common.Audit;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;
using StatusType = ECafe.Domain.Enums.StatusType;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task OptionalServiceInputsUncheckedWalkInStillRejectsChangedTermsAndForeignWaiters()
    {
        await using var fixture = await WalkInDatabaseAsync();
        var request = (await WalkInRequestAsync(fixture)) with { CustomerConsent = false };
        await using var db = fixture.Context();
        Assert.Equal(ErrorCode.WalkInTermsChanged, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
            WalkInService(db).OpenAsync(1001, request with { ExpectedMustVacateAt = request.ExpectedMustVacateAt.AddMinutes(1) }))).Code);
        await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.ForbiddenException>(() =>
            WalkInService(db, actor: 1002).OpenAsync(1001, request));
        Assert.Empty(await db.TableSessions.ToListAsync());
    }

    [StockPostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OptionalServiceInputsWalkInStoresActualConsentAndKeepsTheOriginalAuditOnReplay(bool consent)
    {
        await using var fixture = await WalkInDatabaseAsync();
        var request = (await WalkInRequestAsync(fixture)) with { CustomerConsent = consent };
        var audit = new Mock<IAuditLogService>();
        await using (var db = fixture.Context())
        {
            var service = WalkInService(db, audit: audit);
            var result = await service.OpenAsync(1001, request);
            Assert.Equal(result.Id, (await service.OpenAsync(1001, request with { CustomerConsent = !consent })).Id);
            Assert.Equal(request.ExpectedMustVacateAt, result.MustVacateAt);
        }
        var invocation = Assert.Single(audit.Invocations, call => Equals(call.Arguments[1], AuditActions.WalkInTableOpened));
        using var metadata = JsonDocument.Parse(JsonSerializer.Serialize(invocation.Arguments[2]));
        Assert.Equal(consent, metadata.RootElement.GetProperty("customerConsent").GetBoolean());
        await using var read = fixture.Context();
        Assert.Single(await read.TableSessions.ToListAsync());
        Assert.Empty(await read.Reservations.ToListAsync());
        Assert.Empty(await read.Payments.ToListAsync());
        Assert.Empty(await read.InventoryMovements.ToListAsync());
    }

    [StockPostgresTheory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \t\n")]
    public async Task OptionalServiceInputsItemReasonReplaysCanonicalEmptyAndRejectsChangedText(string? reason)
    {
        await using var fixture = await ItemCancellationDatabaseAsync();
        var request = SelectedRequest() with { Reason = reason };
        var audit = new Mock<IAuditLogService>();
        await using (var db = fixture.Context())
        {
            var service = ItemCancellationService(db, audit: audit);
            var result = await service.CancelForWaiterAsync(1001, 1001, 1001, request);
            Assert.Equal(6m, result.Subtotal);
            await service.CancelForWaiterAsync(1001, 1001, 1001, request with { Reason = "" });
            Assert.Equal(ErrorCode.OrderItemCancellationConflict, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
                service.CancelForWaiterAsync(1001, 1001, 1001, request with { Reason = "Different intent" }))).Code);
        }
        await using var read = fixture.Context();
        Assert.Equal("", Assert.Single(await read.Set<OrderItemCancellation>().ToListAsync()).Reason);
        Assert.Single(audit.Invocations);
        Assert.Equal(1, (await read.OrderItems.SingleAsync(row => row.Id == 1001)).CancelledQuantity);
        Assert.Empty(await read.InventoryMovements.ToListAsync());
        Assert.Empty(await read.Payments.ToListAsync());
    }

    [StockPostgresFact]
    public async Task OptionalServiceInputsParallelBlankReasonsStillCancelOnceAndAllRemainingDoesNotCloseTheTable()
    {
        await using var fixture = await ItemCancellationDatabaseAsync();
        var request = SelectedRequest() with { Reason = null, Items = [new(1001, 2), new(1101, 1)] };
        await using var first = fixture.Context();
        await using var second = fixture.Context();
        await Task.WhenAll(ItemCancellationService(first).CancelForWaiterAsync(1001, 1001, 1001, request),
            ItemCancellationService(second).CancelForWaiterAsync(1001, 1001, 1001, request with { Reason = "  " })).WaitAsync(TimeSpan.FromSeconds(20));
        await using var read = fixture.Context();
        Assert.Single(await read.Set<OrderItemCancellation>().ToListAsync());
        Assert.All(await read.OrderItems.Where(row => row.OrderId == 1001).ToListAsync(), line => Assert.Equal(line.Quantity, line.CancelledQuantity));
        Assert.All(await read.OrderItems.Where(row => row.OrderId != 1001).ToListAsync(), line => Assert.Equal(0, line.CancelledQuantity));
        var order = await read.Orders.SingleAsync(row => row.Id == 1001);
        Assert.Equal(StatusIds.Build(StatusType.Order, (int)OrderStatus.Cancelled), order.StatusId);
        Assert.Equal("", order.CancellationReason);
        Assert.Null((await read.TableSessions.SingleAsync(row => row.Id == 1001)).ClosedAt);
        Assert.Empty(await read.Payments.ToListAsync());
    }

    [StockPostgresFact]
    public async Task OptionalServiceInputsPreparingSelectionStillWaitsForKitchenAndKeepsItsDecisionReasonMandatory()
    {
        await using var fixture = await ItemCancellationDatabaseAsync();
        await using (var db = fixture.Context())
        {
            await SendService(db).SendAsync(1001, 1001, 1001);
            await Service(db).AcceptAsync(1001, 1001);
            await Service(db).StartPreparingAsync(1001, 1001);
            await ItemCancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, SelectedRequest() with { Reason = null });
            Assert.Equal(0, (await db.OrderItems.SingleAsync(row => row.Id == 1001)).CancelledQuantity);
            Assert.Equal("", (await db.OrderCancellationRequests.SingleAsync()).Reason);
        }
        await using (var db = fixture.Context())
        {
            await Assert.ThrowsAsync<BusinessRuleException>(() => RequestService(db, true).DecideAsync(1001, 1001, new(true, "", true)));
            await RequestService(db, true).DecideAsync(1001, 1001, new(true, "Unused selected ingredients", true));
        }
        await using var read = fixture.Context();
        Assert.Equal(1, (await read.OrderItems.SingleAsync(row => row.Id == 1001)).CancelledQuantity);
        Assert.Equal(6m, await read.OrderItems.Where(row => row.OrderId == 1001).SumAsync(row => row.LineTotal));
        Assert.Equal(1.5m, (await read.InventoryItems.SingleAsync()).QuantityOnHand);
        Assert.Equal(0.25m, Assert.Single(await read.InventoryMovements.Where(row => row.MovementTypeId == 6).ToListAsync()).QuantityChange);
        Assert.Empty(await read.Payments.ToListAsync());
    }

    [StockPostgresFact]
    public async Task OptionalServiceInputsCustomerEmptyReasonStillRequiresOwnSessionAndWaiterForward()
    {
        await using var fixture = await ItemCancellationDatabaseAsync();
        await using (var db = fixture.Context())
        {
            db.Users.Add(new User { Id = 1003, Name = "Customer", Surname = "Test", Email = "optional@example.test", Phone = "1003",
                Password = "test", IsActive = true, RoleId = 5 });
            (await db.TableSessions.SingleAsync(row => row.Id == 1001)).CustomerUserId = 1003;
            await db.SaveChangesAsync();
            await SendService(db).SendAsync(1001, 1001, 1001);
            await Service(db).AcceptAsync(1001, 1001);
            await Service(db).StartPreparingAsync(1001, 1001);
        }
        var request = SelectedRequest() with { Reason = null };
        await using (var db = fixture.Context())
        {
            var service = ItemCancellationService(db, actor: 1003, customer: true);
            await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.NotFoundException>(() => service.CancelForCustomerAsync(1002, 1002, request));
            var result = await service.CancelForCustomerAsync(1001, 1001, request);
            Assert.Equal((int)OrderCancellationRequestStatus.AwaitingWaiter, result.CancellationRequest!.StatusId);
            await Assert.ThrowsAsync<BusinessRuleException>(() => RequestService(db, true).DecideAsync(1001, 1001, new(true, "Too early")));
        }
        await using (var db = fixture.Context()) await RequestService(db, false).ForwardAsync(1001, 1001, 1001);
        await using (var db = fixture.Context()) await RequestService(db, true).DecideAsync(1001, 1001, new(true, "Confirmed", false));
        await using var read = fixture.Context();
        Assert.Equal("", (await read.OrderCancellationRequests.SingleAsync()).Reason);
        Assert.Equal(1, (await read.OrderItems.SingleAsync(row => row.Id == 1001)).CancelledQuantity);
        Assert.Equal(6m, await read.OrderItems.Where(row => row.OrderId == 1001).SumAsync(row => row.LineTotal));
    }
}
