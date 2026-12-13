using System.Text.Json;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Reservation.Conversion;
using ECafe.Application.Services.Reservation.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ECafe.Tests;

public sealed class ReservationOrderConversionTests
{
    [Fact]
    public async Task CreationOnlyMaterializesExactAcceptedTermsWithoutSendingReservingConsumingOrPaying()
    {
        await using var f = new ReservationOrderConversionFixture();
        var body = await f.AcceptedAsync();
        var context = await f.Service.GetAsync(100, 1, ReservationOfferAudience.AssignedWaiter, default);
        Assert.True(context.CanConvert);
        var receipt = await f.Service.ConvertAsync(1, 100, body, default);
        Assert.False(receipt.IsReplay);
        Assert.Equal(new[] { "user", "restaurant", "table" }, f.Locks);
        var result = receipt.Context.Conversion!;
        Assert.Equal(10, result.ActorUserId);
        Assert.Equal(1, result.Accepted.ActorUserId);
        Assert.Equal(context.CandidateConsent!.Total, result.Order.Subtotal);
        Assert.Equal(context.CandidateConsent.Items.Select(row => (row.ItemId, row.Name, row.Quantity, row.Note, row.UnitPrice, row.LineAmount)),
            result.Order.Items.Select(row => (row.ItemId, row.Name, row.Quantity, row.Note, row.UnitPrice, row.LineTotal)));
        var order = await f.Db.Orders.SingleAsync();
        Assert.Equal((int)OrderSource.Waiter, order.SourceId);
        Assert.Equal(StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Created), order.StatusId);
        Assert.Null(order.SentToKitchenAt);
        Assert.Null(order.StockReservedAt);
        Assert.Null(order.PreparingAt);
        Assert.Empty(await f.Db.OrderStockReservations.ToListAsync());
        Assert.Empty(await f.Db.InventoryMovements.ToListAsync());
        Assert.Empty(await f.Db.Payments.ToListAsync());
        Assert.Equal(2, await f.Db.ReservationSelectionRevisions.CountAsync());
        Assert.Equal(1, await f.Db.ReservationProductConsents.CountAsync());
        Assert.False(ReservationPreselectionPolicy.Ready);
        Assert.True(receipt.Context.CanSendToKitchen);
        Assert.False(receipt.Context.CanConvert);
    }

    [Fact]
    public async Task ANewUuidCannotConvertAgainEvenAfterFullCancellationClosedSessionAndChangedCatalog()
    {
        await using var f = new ReservationOrderConversionFixture();
        var body = await f.AcceptedAsync();
        var first = await f.Service.ConvertAsync(1, 100, body, default);
        var order = await f.Db.Orders.Include(row => row.OrderItems).SingleAsync();
        order.StatusId = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Cancelled);
        order.CancelledAt = DateTime.UtcNow;
        foreach (var row in order.OrderItems) { row.CancelledQuantity = row.Quantity; row.LineTotal = 0; }
        (await f.Db.TableSessions.SingleAsync()).ClosedAt = DateTime.UtcNow;
        (await f.Db.Items.FirstAsync()).BasePrice++;
        (await f.Db.Reservations.SingleAsync()).CompletedAt = DateTime.UtcNow;
        await f.Db.SaveChangesAsync();
        var replay = await f.Service.ConvertAsync(1, 100, body with { RequestId = Guid.NewGuid() }, default);
        Assert.True(replay.IsReplay);
        Assert.Equal(first.Context.Conversion!.Id, replay.Context.Conversion!.Id);
        Assert.Equal(first.Context.Conversion.Accepted.Total, replay.Context.Conversion.Accepted.Total);
        Assert.Equal(0, replay.Context.Conversion.Order.Subtotal);
        Assert.Equal(body.RequestId, replay.Context.Conversion.RequestId);
        Assert.False(replay.Context.CanSendToKitchen);
        Assert.Single(await f.Db.Orders.ToListAsync());
        Assert.Single(await f.Db.ReservationOrderConversions.ToListAsync());
    }

    [Theory]
    [InlineData("arrival")]
    [InlineData("seat")]
    [InlineData("closed")]
    [InlineData("customer")]
    [InlineData("waiter")]
    [InlineData("role")]
    [InlineData("session")]
    [InlineData("price")]
    [InlineData("available")]
    [InlineData("contract")]
    public async Task AChangeWhileWaitingCannotCreateAnyPartialOrder(string change)
    {
        await using var f = new ReservationOrderConversionFixture();
        var body = await f.AcceptedAsync();
        f.AtTableLock = async () =>
        {
            switch (change)
            {
                case "arrival": (await f.Db.Reservations.SingleAsync()).ArrivedAt = null; break;
                case "seat": (await f.Db.Reservations.SingleAsync()).SeatedAt = null; break;
                case "closed": (await f.Db.TableSessions.SingleAsync()).ClosedAt = DateTime.UtcNow; break;
                case "customer": (await f.Db.TableSessions.SingleAsync()).CustomerUserId = 3; break;
                case "waiter": (await f.Db.TableSessions.SingleAsync()).WaiterUserId = 2; break;
                case "role": (await f.Db.UserRestaurants.SingleAsync(row => row.UserId == 10)).IsActive = false; break;
                case "session": (await f.Db.UserRefreshTokens.SingleAsync(row => row.UserId == 10)).ExpiresAt = DateTime.UtcNow.AddMinutes(-1); break;
                case "price": (await f.Db.Items.FirstAsync()).BasePrice++; break;
                case "available": (await f.Db.Items.FirstAsync()).IsAvailable = false; break;
                case "contract": (await f.Db.RestaurantContracts.SingleAsync()).EndDate = DateTime.UtcNow.AddDays(-1); break;
            }
            await f.Db.SaveChangesAsync();
        };
        await Assert.ThrowsAnyAsync<BaseException>(() => f.Service.ConvertAsync(1, 100, body, default));
        Assert.Empty(await f.Db.Orders.ToListAsync());
        Assert.Empty(await f.Db.ReservationOrderConversions.ToListAsync());
    }

    [Fact]
    public async Task OwnershipReadOnlyAndRequestRecoveryDoNotIntroduceAnotherCreationPath()
    {
        await using var f = new ReservationOrderConversionFixture();
        var body = await f.AcceptedAsync();
        var first = await f.Service.ConvertAsync(1, 100, body, default);
        var same = await f.Service.GetRequestAsync(1, 100, body.RequestId, default);
        Assert.Equal(first.Context.Conversion!.Id, same.Context.Conversion!.Id);
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.GetRequestAsync(1, 100, Guid.NewGuid(), default));
        await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.ConvertAsync(1, 100, body with { ConsentId = body.ConsentId + 1 }, default));
        f.B.SignIn(1, 5);
        var customer = await f.Service.GetAsync(100, null, ReservationOfferAudience.Customer, default);
        Assert.NotNull(customer.Conversion);
        Assert.False(customer.CanConvert);
        Assert.False(customer.CanSendToKitchen);
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.ConvertAsync(1, 100, body, default));
        f.B.SignIn(2, 3);
        Assert.NotNull((await f.Service.GetAsync(100, 1, ReservationOfferAudience.Restaurant, default)).Conversion);
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.ConvertAsync(1, 100, body, default));
        f.B.SignIn(3, 5);
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.GetAsync(100, null, ReservationOfferAudience.Customer, default));
    }

    [Fact]
    public async Task FreeNonemptyIncludedTermsCreateAZeroAmountOrderAndImmutableBinding()
    {
        await using var f = new ReservationOrderConversionFixture();
        foreach (var product in await f.Db.Items.ToListAsync()) product.BasePrice = 0;
        await f.Db.SaveChangesAsync();
        var body = await f.AcceptedAsync();
        var created = await f.Service.ConvertAsync(1, 100, body, default);
        Assert.Equal(0, created.Context.Conversion!.Order.Subtotal);
        Assert.NotEmpty(created.Context.Conversion.Order.Items);
        var binding = await f.Db.ReservationOrderConversions.SingleAsync();
        binding.RequestId = Guid.NewGuid();
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Db.SaveChangesAsync());
    }

    [Fact]
    public void StrictBodyCannotSmugglePricesQuantitiesOrMissingBaselines()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CreateReservationOrderConversionRequest>("{\"RequestId\":\"00000000-0000-0000-0000-000000000001\"}"));
        var body = new CreateReservationOrderConversionRequest(Guid.NewGuid(), 77, 2, 1, 1, 1);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CreateReservationOrderConversionRequest>(JsonSerializer.Serialize(body).Replace("}", ",\"price\":0}")));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(6)]
    public async Task AnotherSelectedRoleCannotWriteEvenWithAWaiterSession(int role)
    {
        await using var f = new ReservationOrderConversionFixture();
        var body = await f.AcceptedAsync();
        f.B.SignIn(10, role);
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.ConvertAsync(1, 100, body, default));
        Assert.Empty(await f.Db.Orders.ToListAsync());
    }

    [Fact]
    public async Task MissingOrUnavailableHistoricalResultCannotBecomePermissionToCreateAnotherOrder()
    {
        await using var f = new ReservationOrderConversionFixture();
        var body = await f.AcceptedAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.GetRequestAsync(1, 100, Guid.NewGuid(), default));
        await f.Service.ConvertAsync(1, 100, body, default);
        (await f.Db.Orders.SingleAsync()).IsDeleted = true;
        await f.Db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.ConvertAsync(1, 100, body with { RequestId = Guid.NewGuid() }, default));
        Assert.Equal(ErrorCode.ConversionResultUnavailable, error.Code);
        Assert.Single(await f.Db.Orders.IgnoreQueryFilters().ToListAsync());
        Assert.Single(await f.Db.ReservationOrderConversions.ToListAsync());
    }
}
