using ECafe.Application.DTOs.Dashboard;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Domain.Enums;
using ECafe.Domain.Constants;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using View = ECafe.Application.Mappings.DashboardReportDetailMapper;

namespace ECafe.Infrastructure.Repositories.Dashboard;

public sealed partial class DashboardRepository
{
    /// <summary>Yalnız faktiki Ready vaxtını istehsal sayır; qismən ləğvin tarixi say/maya bölgüsü bilinməyəndə cari qiymətlə boşluğu doldurmur.</summary>
    private async Task<DashboardReportData> ReadProductionReportAsync(DashboardScope scope, DashboardPeriod period, DashboardReportRequest request,
        int pageIndex, bool export, CancellationToken token)
    {
        var ids = Restaurants(scope).Select(row => row.Id);
        var query = db.OrderItems.AsNoTracking().Where(line => ids.Contains(line.Order.RestaurantId) && !line.Order.IsDeleted &&
            line.Order.Table.RestaurantId == line.Order.RestaurantId && line.Order.ReadyAt >= period.StartUtc && line.Order.ReadyAt < period.EndUtc && line.Quantity > 0)
            .Select(line => new { line.Id, line.OrderId, Restaurant = line.Order.Restaurant.Name, line.NameSnapshot, line.Order.ReadyAt, line.Quantity,
                KnownQuantity = line.CancelledQuantity == 0, KnownCost = line.CancelledQuantity == 0 && line.IngredientCostSnapshot != null && line.IngredientCostSnapshot >= 0 &&
                    line.ConsumedQuantitySnapshot == line.Quantity, line.IngredientCostSnapshot });
        var totals = await query.GroupBy(_ => 1).Select(group => new { Count = group.Count(), Quantity = group.Sum(row => row.KnownQuantity ? row.Quantity : 0),
            MissingQuantity = group.Count(row => !row.KnownQuantity), MissingCost = group.Count(row => !row.KnownCost),
            Cost = group.Sum(row => row.KnownCost ? row.IngredientCostSnapshot ?? 0 : 0) }).SingleOrDefaultAsync(token);
        var count = totals?.Count ?? 0;
        var page = ReportPage(count, pageIndex, export);
        var rows = await query.OrderByDescending(row => row.ReadyAt).ThenByDescending(row => row.OrderId).ThenBy(row => row.Id)
            .Skip(page.Skip).Take(page.Take).ToListAsync(token);
        var preparing = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Preparing);
        var metrics = new List<DashboardMetric> { View.Metric("productionRows", count),
            View.Metric("incompleteQuantityRows", totals?.MissingQuantity ?? 0), View.Metric("incompleteCostRows", totals?.MissingCost ?? 0),
            View.Metric("preparingOrders", await db.Orders.CountAsync(order => ids.Contains(order.RestaurantId) && order.StatusId == preparing &&
                order.ReadyAt == null && order.PreparingAt >= period.StartUtc && order.PreparingAt < period.EndUtc, token)),
            View.Metric("recordedWasteMovements", await db.InventoryMovements.CountAsync(row => ids.Contains(row.RestaurantId) &&
                row.MovementTypeId == (int)InventoryMovementTypeCode.Waste && row.CreatedAt >= period.StartUtc && row.CreatedAt < period.EndUtc, token)) };
        if (totals is { MissingQuantity: 0 }) metrics.Add(View.Metric("producedUnits", totals.Quantity));
        if (totals is { MissingCost: 0 }) metrics.Add(View.Metric("productionCost", totals.Cost, TableSessionBillingPolicy.Currency));
        var result = View.Map(count, "orderId:number restaurant product readyAt:datetime producedQuantity:number productionUnitCost:number productionCost:currency", rows.Select(row =>
            View.Row(row.Id.ToString(), row.OrderId, row.Restaurant, row.NameSnapshot, row.ReadyAt, row.KnownQuantity ? row.Quantity : (int?)null,
                row.KnownCost ? InventoryCostPolicy.RoundAmount(row.IngredientCostSnapshot!.Value / row.Quantity) : (decimal?)null,
                row.KnownCost ? row.IngredientCostSnapshot : null)), metrics.ToArray());
        if (request.Period == DashboardFilterCodes.Period.Year)
        {
            var months = new List<DashboardReportMonth>();
            for (var month = 1; month <= 12; month++)
            {
                var day = new DateOnly(period.From.Year, month, 1);
                var start = SettlementReportPeriodPolicy.Boundary(day, request.DayStartHour ?? 0, period.TimeZone);
                var end = SettlementReportPeriodPolicy.Boundary(day.AddMonths(1), request.DayStartHour ?? 0, period.TimeZone);
                var sum = await query.Where(row => row.ReadyAt >= start && row.ReadyAt < end).GroupBy(_ => 1).Select(group => new
                {
                    Quantity = group.Sum(row => row.KnownQuantity ? row.Quantity : 0), MissingQuantity = group.Count(row => !row.KnownQuantity),
                    MissingCost = group.Count(row => !row.KnownCost), Cost = group.Sum(row => row.KnownCost ? row.IngredientCostSnapshot ?? 0 : 0)
                }).SingleOrDefaultAsync(token);
                months.Add(new(month, sum is { MissingQuantity: > 0 } ? null : sum?.Quantity ?? 0,
                    sum is { MissingCost: > 0 } ? null : sum?.Cost ?? 0, sum is { MissingCost: > 0 } or { MissingQuantity: > 0 }));
            }
            result = result with { Months = months };
        }
        return result;
    }
}
