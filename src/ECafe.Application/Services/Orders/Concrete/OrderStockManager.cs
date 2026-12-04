using ECafe.Application.Mappings;
using ECafe.Application.Repositories.InventoryItem;
using ECafe.Application.Repositories.InventoryMovement;
using ECafe.Application.Repositories.Recipe;
using ECafe.Application.Repository;
using ECafe.Application.Services.InventoryMovement.Abstract;
using ECafe.Application.Services.Orders.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Orders.Concrete;

public sealed class OrderStockManager(IRecipeRepository recipes, IInventoryItemRepository stock,
    IInventoryMovementRepository movements, IInventoryLowStockNotifier lowStock,
    IBaseRepository<OrderStockReservation> reservations, TimeProvider clock) : IOrderStockService
{
    /// <summary>Masa kilidini saxlayan çağıranın transaction-ında resepti dondurur və fiziki qalığa toxunmadan inqrediyentləri ayırır.</summary>
    public async Task ReserveAsync(Order order, CancellationToken cancellationToken)
        => await ReserveRowsAsync(order, cancellationToken);

    /// <summary>Ayrılmış resept nüsxəsini eyni stok kilidində bir dəfə sərf edir; köhnə göndərilmiş sifarişləri ilk hazırlamada atomik ayırır.</summary>
    public async Task ConsumeAsync(Order order, CancellationToken cancellationToken)
    {
        await EnsureNotConsumedAsync(order, cancellationToken);
        var rows = order.StockReservedAt.HasValue
            ? await reservations.QueryTracked(row => row.OrderId == order.Id && row.RestaurantId == order.RestaurantId).ToListAsync(cancellationToken)
            : await ReserveRowsAsync(order, cancellationToken);
        var inventory = await LoadReservedInventoryAsync(order, rows, true, cancellationToken);
        var costByLine = order.OrderItems.Where(line => !line.IsDeleted).ToDictionary(line => line.Id, _ => (decimal?)0m);
        foreach (var group in rows.GroupBy(row => row.InventoryItemId).OrderBy(group => group.Key))
        {
            var item = inventory[group.Key];
            var before = item.QuantityOnHand;
            foreach (var row in group)
            {
                item.QuantityReserved -= row.Quantity;
                var cost = InventoryCostPolicy.Remove(item, row.Quantity);
                costByLine[row.OrderItemId] += cost;
                await movements.Add(OrderStockMovementMapper.Map(order,
                    new(row.OrderItemId, row.InventoryItemId, row.UnitId, row.Quantity), cost));
                row.State = OrderStockReservationState.Consumed;
                row.CompletedAt = UtcNow();
            }
            await lowStock.NotifyAsync(item, item.Unit, before, cancellationToken);
        }
        foreach (var line in order.OrderItems.Where(line => !line.IsDeleted))
            line.IngredientCostSnapshot = costByLine[line.Id];
        // Status, audit, bildiriş və stok çağıranın vahid DbContext transaction-ında saxlanılır.
    }

    /// <summary>Hazırlanmamış sifarişin ayrılmış miqdarını azad edir; fiziki qalıq, maya və sərfiyyat hərəkəti yaratmır.</summary>
    public async Task ReleaseAsync(Order order, CancellationToken cancellationToken)
    {
        var rows = await reservations.QueryTracked(row => row.OrderId == order.Id && row.RestaurantId == order.RestaurantId)
            .ToListAsync(cancellationToken);
        if (!order.StockReservedAt.HasValue && rows.Count == 0) return;
        await EnsureNotConsumedAsync(order, cancellationToken);
        var inventory = await LoadReservedInventoryAsync(order, rows, false, cancellationToken);
        foreach (var row in rows)
        {
            inventory[row.InventoryItemId].QuantityReserved -= row.Quantity;
            row.State = OrderStockReservationState.Released;
            row.CompletedAt = UtcNow();
        }
    }

    /// <summary>Bütün reseptləri yoxlayıb eyni ardıcıllıqda anbar sətirlərini kilidləyir; ayrılma izi ilə sayğacı birlikdə yaradır.</summary>
    private async Task<List<OrderStockReservation>> ReserveRowsAsync(Order order, CancellationToken cancellationToken)
    {
        if (order.StockReservedAt.HasValue || await reservations.Query(row => row.OrderId == order.Id).AnyAsync(cancellationToken))
            throw new BusinessRuleException(ErrorCode.KitchenOrderStockStateInvalid);
        await EnsureNotConsumedAsync(order, cancellationToken);
        var ids = order.OrderItems.Where(line => !line.IsDeleted).Select(line => line.ItemId).Distinct().ToArray();
        var recipeRows = await recipes.Query(recipe => recipe.RestaurantId == order.RestaurantId && ids.Contains(recipe.ItemId) && recipe.IsActive)
            .AsNoTracking().Include(recipe => recipe.Unit).Include(recipe => recipe.Item).ToListAsync(cancellationToken);
        var ingredientIds = recipeRows.Select(recipe => recipe.InventoryItemId).Distinct().Order().ToArray();
        await stock.LockForStockChangeAsync(order.RestaurantId, ingredientIds, cancellationToken);
        var inventory = await stock.QueryTracked(item => item.RestaurantId == order.RestaurantId && ingredientIds.Contains(item.Id))
            .Include(item => item.Unit).ToDictionaryAsync(item => item.Id, cancellationToken);
        var plan = OrderStockPolicy.BuildPlan(order, recipeRows, inventory);
        var lines = order.OrderItems.ToDictionary(line => line.Id);
        var now = UtcNow();
        var result = plan.Select(row => new OrderStockReservation
        {
            RestaurantId = order.RestaurantId, OrderId = order.Id, OrderItemId = row.OrderItemId,
            ItemId = lines[row.OrderItemId].ItemId, OrderItemQuantity = lines[row.OrderItemId].Quantity,
            InventoryItemId = row.InventoryItemId, UnitId = row.UnitId, Quantity = row.Quantity,
            State = OrderStockReservationState.Reserved, CreatedAt = now
        }).ToList();
        foreach (var row in result) inventory[row.InventoryItemId].QuantityReserved += row.Quantity;
        await reservations.AddRangeAsync(result);
        order.StockReservedAt = now;
        return result;
    }

    /// <summary>Dondurulmuş sətrlərin sifarişə və vahidə uyğunluğunu, tamlığını və ayrılmış qalığı mutasiyadan əvvəl kilid altında yoxlayır.</summary>
    private async Task<Dictionary<int, ECafe.Domain.Entities.InventoryItem>> LoadReservedInventoryAsync(Order order,
        List<OrderStockReservation> rows, bool requireActive, CancellationToken token)
    {
        var lines = order.OrderItems.Where(line => !line.IsDeleted).ToDictionary(line => line.Id);
        if (!order.StockReservedAt.HasValue || rows.Count == 0 ||
            rows.Select(row => row.OrderItemId).Distinct().Count() != lines.Count ||
            rows.GroupBy(row => new { row.OrderItemId, row.InventoryItemId }).Any(group => group.Count() != 1) ||
            rows.Any(row => row.State != OrderStockReservationState.Reserved || row.CompletedAt.HasValue || row.Quantity <= 0 ||
                row.OrderId != order.Id || row.RestaurantId != order.RestaurantId ||
                !lines.TryGetValue(row.OrderItemId, out var line) || line.Quantity != row.OrderItemQuantity || line.ItemId != row.ItemId))
            throw new BusinessRuleException(ErrorCode.KitchenOrderStockStateInvalid);
        var ids = rows.Select(row => row.InventoryItemId).Distinct().Order().ToArray();
        await stock.LockForStockChangeAsync(order.RestaurantId, ids, token);
        var query = stock.QueryTracked(item => item.RestaurantId == order.RestaurantId && ids.Contains(item.Id));
        if (requireActive) query = query.Include(item => item.Unit);
        var inventory = await query.ToDictionaryAsync(item => item.Id, token);
        foreach (var group in rows.GroupBy(row => row.InventoryItemId))
        {
            var quantity = group.Sum(row => row.Quantity);
            if (!inventory.TryGetValue(group.Key, out var item) ||
                requireActive && (!item.IsActive || item.Unit == null || item.Unit.IsDeleted) || group.Any(row => row.UnitId != item.UnitId) ||
                item.QuantityReserved < quantity || item.QuantityOnHand < item.QuantityReserved)
                throw new BusinessRuleException(ErrorCode.KitchenOrderStockStateInvalid);
        }
        return inventory;
    }

    /// <summary>Yumşaq silinmiş sərfiyyat da təkrar stok silinməsini və sonradan ayırmanı dayandırır.</summary>
    private async Task EnsureNotConsumedAsync(Order order, CancellationToken token)
    {
        if (await movements.Query().IgnoreQueryFilters().AnyAsync(movement => movement.RestaurantId == order.RestaurantId &&
            movement.RelatedOrderId == order.Id && movement.MovementTypeId == (int)InventoryMovementTypeCode.OrderConsumption, token))
            throw new BusinessRuleException(ErrorCode.KitchenOrderStockStateInvalid);
    }

    /// <summary>Rezerv izinin vaxtını PostgreSQL dəqiqliyində UTC kimi saxlayır.</summary>
    private DateTime UtcNow()
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMicrosecond, DateTimeKind.Utc);
    }
}
