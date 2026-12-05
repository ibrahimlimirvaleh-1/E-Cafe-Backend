using AutoMapper;
using AutoMapper.QueryableExtensions;
using ECafe.Application.DTOs.InventoryMovement;
using ECafe.Application.Mappings;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task HistoryProjectsOnlyThePreparedUnitsAfterCancellationBeforePreparation()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        await using (var db = f.Context())
        {
            await SendService(db).SendAsync(1001, 1001, 1001);
            await ItemCancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, SelectedRequest());
            await Service(db).AcceptAsync(1001, 1001);
            await Service(db).StartPreparingAsync(1001, 1001);
        }

        await using var read = f.Context();
        var history = await PreparationHistory(read).ToListAsync();
        Assert.Equal(2, history.Count);
        Assert.Equal(1, history[0].OrderItemQuantity);
        Assert.Equal(1, history[1].OrderItemQuantity);
        Assert.Equal(-0.25m, history[0].QuantityChange);
        Assert.Equal(-0.5m, history.Sum(row => row.QuantityChange));
        var line = await read.OrderItems.AsNoTracking().SingleAsync(row => row.Id == 1001);
        Assert.Equal(2, line.Quantity);
        Assert.Equal(1, line.CancelledQuantity);
        Assert.Equal(1, line.ConsumedQuantitySnapshot);
        Assert.Equal(6m, await read.OrderItems.Where(row => row.OrderId == 1001).SumAsync(row => row.LineTotal));
        var ingredient = await read.InventoryItems.AsNoTracking().SingleAsync();
        Assert.Equal(1.5m, ingredient.QuantityOnHand);
        Assert.Equal(0m, ingredient.QuantityReserved);
        Assert.Empty(await read.Payments.AsNoTracking().ToListAsync());
        Assert.Empty(read.ChangeTracker.Entries());
    }

    [StockPostgresFact]
    public async Task CancellationAfterPreparationCannotRewriteThePreviouslyConsumedProductCount()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        await using (var db = f.Context())
        {
            await SendService(db).SendAsync(1001, 1001, 1001);
            await Service(db).AcceptAsync(1001, 1001);
            await Service(db).StartPreparingAsync(1001, 1001);
        }
        await using (var read = f.Context())
        {
            var before = await PreparationHistory(read).FirstAsync();
            Assert.Equal(2, before.OrderItemQuantity);
            Assert.Equal(-0.5m, before.QuantityChange);
        }
        await using (var db = f.Context())
            await ItemCancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, SelectedRequest());
        await using (var db = f.Context())
            await RequestService(db, true).DecideAsync(1001, 1001, new(true, "Ingredients already used", false));

        await using var after = f.Context();
        var history = await PreparationHistory(after).ToListAsync();
        Assert.Equal(2, history[0].OrderItemQuantity);
        Assert.Equal(-0.5m, history[0].QuantityChange);
        var line = await after.OrderItems.AsNoTracking().SingleAsync(row => row.Id == 1001);
        Assert.Equal(1, line.Quantity - line.CancelledQuantity);
        Assert.Equal(2, line.ConsumedQuantitySnapshot);
        Assert.Equal(6m, await after.OrderItems.Where(row => row.OrderId == 1001).SumAsync(row => row.LineTotal));
        Assert.Equal(1.25m, (await after.InventoryItems.AsNoTracking().SingleAsync()).QuantityOnHand);
        Assert.False(await after.InventoryMovements.AnyAsync(row => row.MovementTypeId == (int)InventoryMovementTypeCode.StockReturn));
        Assert.Empty(after.ChangeTracker.Entries());
    }

    /// <summary>İstehsaldakı AutoMapper proyeksiyasını PostgreSQL-də işlədir; yalnız test restoranının sərfiyyatını izləməsiz oxuyur.</summary>
    private static IQueryable<InventoryMovementHistoryResponse> PreparationHistory(ECafeDbContext db)
        => db.InventoryMovements.AsNoTracking().Where(row => row.RestaurantId == 1001 && row.RelatedOrderId == 1001 &&
                row.MovementTypeId == (int)InventoryMovementTypeCode.OrderConsumption)
            .OrderBy(row => row.RelatedOrderItemId)
            .ProjectTo<InventoryMovementHistoryResponse>(new MapperConfiguration(config => config.AddProfile<InventoryMovementProfile>(),
                Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance));
}
