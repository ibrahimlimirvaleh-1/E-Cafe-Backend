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
    /// <summary>Yalnız satınalma girişlərini öz tarixi miqdar/vahid və dəyəri ilə göstərir; ilkin qalıq/qaytarma/düzəliş daxil deyil.</summary>
    private async Task<DashboardReportData> ReadPurchaseReportAsync(DashboardScope scope, DashboardPeriod period, DashboardReportRequest request,
        int pageIndex, bool export, CancellationToken token)
    {
        var ids = Restaurants(scope).Select(row => row.Id);
        var query = db.InventoryMovements.AsNoTracking().Where(row => ids.Contains(row.RestaurantId) &&
            row.InventoryItem.RestaurantId == row.RestaurantId && row.MovementTypeId == (int)InventoryMovementTypeCode.Purchase &&
            row.QuantityChange > 0 && row.CreatedAt >= period.StartUtc && row.CreatedAt < period.EndUtc);
        var totals = await query.GroupBy(_ => 1).Select(group => new { Count = group.Count(), Amount = group.Sum(row => row.CostAmount >= 0 ? row.CostAmount ?? 0 : 0),
            Missing = group.Count(row => row.CostAmount == null || row.CostAmount < 0) }).SingleOrDefaultAsync(token);
        var count = totals?.Count ?? 0;
        var page = ReportPage(count, pageIndex, export);
        var rows = await query.OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id).Skip(page.Skip).Take(page.Take)
            .Select(row => new { row.Id, Restaurant = row.InventoryItem.Restaurant.Name, row.InventoryItem.Name,
                row.CreatedAt, row.QuantityChange, Unit = row.Unit.Code, CostAmount = row.CostAmount >= 0 ? row.CostAmount : null }).ToListAsync(token);
        var metrics = new List<DashboardMetric> { View.Metric("purchaseRows", count), View.Metric("incompleteCostRows", totals?.Missing ?? 0) };
        if (totals is { Missing: 0 }) metrics.Add(View.Metric("purchaseAmount", totals.Amount, TableSessionBillingPolicy.Currency));
        var result = View.Map(count, "restaurant ingredient purchasedAt:datetime quantity:number unit purchaseUnitPrice:number purchaseAmount:currency", rows.Select(row =>
            View.Row(row.Id.ToString(), row.Restaurant, row.Name, row.CreatedAt, row.QuantityChange, row.Unit,
                row.CostAmount.HasValue ? InventoryCostPolicy.RoundAmount(row.CostAmount.Value / row.QuantityChange) : (decimal?)null, row.CostAmount)), metrics.ToArray());
        if (request.Period == DashboardFilterCodes.Period.Year)
        {
            var months = new List<DashboardReportMonth>();
            for (var month = 1; month <= 12; month++)
            {
                var day = new DateOnly(period.From.Year, month, 1);
                var start = SettlementReportPeriodPolicy.Boundary(day, request.DayStartHour ?? 0, period.TimeZone);
                var end = SettlementReportPeriodPolicy.Boundary(day.AddMonths(1), request.DayStartHour ?? 0, period.TimeZone);
                var sum = await query.Where(row => row.CreatedAt >= start && row.CreatedAt < end).GroupBy(_ => 1)
                    .Select(group => new { Amount = group.Sum(row => row.CostAmount >= 0 ? row.CostAmount ?? 0 : 0), Missing = group.Count(row => row.CostAmount == null || row.CostAmount < 0) }).SingleOrDefaultAsync(token);
                months.Add(new(month, null, sum is { Missing: > 0 } ? null : sum?.Amount ?? 0, sum is { Missing: > 0 }));
            }
            result = result with { Months = months };
        }
        return result;
    }
}
