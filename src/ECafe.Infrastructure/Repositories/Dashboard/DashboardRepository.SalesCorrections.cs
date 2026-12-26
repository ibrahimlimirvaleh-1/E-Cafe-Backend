using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Dashboard;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Domain.Constants;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using View = ECafe.Application.Mappings.DashboardReportDetailMapper;

namespace ECafe.Infrastructure.Repositories.Dashboard;

public sealed partial class DashboardRepository
{
    /// <summary>İlkin satış vaxtını dəyişmədən ayrıca düzəlişi öz UTC vaxtı və restoranın hesabat intervalı üzrə süzür.</summary>
    private IQueryable<ClosedSaleCorrection> SaleCorrections(DashboardScope scope, DashboardReportRequest request)
    {
        if (scope.IsTest) throw new BadRequestException(ErrorCode.DashboardFilterInvalid);
        var restaurants = Restaurants(scope).Where(row => !request.DataRestaurantId.HasValue || row.Id == request.DataRestaurantId);
        var rows = db.Set<ClosedSaleCorrection>().AsNoTracking().Where(row => restaurants.Any(restaurant => restaurant.Id == row.RestaurantId) &&
            (!request.TableSessionId.HasValue || row.TableSessionId == request.TableSessionId) &&
            (!request.OrderId.HasValue || row.OrderId == request.OrderId) &&
            (!request.SalesWaiterId.HasValue || row.SalesWaiterId == request.SalesWaiterId) &&
            (!request.ItemId.HasValue || db.OrderItems.IgnoreQueryFilters().Any(line => line.Id == row.OrderItemId && line.ItemId == request.ItemId)));
        if (!HasReceiptFilters(request)) return rows;
        var matchingOrders = OrdersWithMatchingReceipt(scope, request);
        return rows.Where(row => matchingOrders.Contains(row.OrderId));
    }

    /// <summary>Sahibkarın və platformanın icazəli scope-unda mənfi sətirləri, həqiqi tam yekunu və CSV məlumatını qaytarır.</summary>
    private async Task<DashboardReportData> ReadSalesCorrectionsReportAsync(DashboardScope scope, DashboardPeriod period,
        DashboardReportRequest request, bool export, CancellationToken token)
    {
        var query = SaleCorrections(scope, request).Where(row => row.RecordedAtUtc >= period.StartUtc && row.RecordedAtUtc < period.EndUtc);
        var totals = await query.GroupBy(_ => 1).Select(rows => new
        {
            Count = rows.Count(), Sales = rows.Sum(row => row.SalesReduction), Commission = rows.Sum(row => row.CommissionReduction)
        }).SingleOrDefaultAsync(token);
        var count = totals?.Count ?? 0;
        var page = ReportPage(count, request.PageIndex, export);
        var rows = await query.OrderByDescending(row => row.RecordedAtUtc).ThenByDescending(row => row.Id)
            .Skip(page.Skip).Take(page.Take).Select(row => new
            {
                row.Id, row.RestaurantId, row.TableSessionId, row.OrderId, row.OrderItemId, row.SalesWaiterId,
                row.RecordedAtUtc, row.Kind, row.Quantity, row.SalesReduction, row.CommissionRate, row.CommissionReduction,
                Restaurant = db.Restaurants.Where(restaurant => restaurant.Id == row.RestaurantId).Select(restaurant => restaurant.Name).First(),
                Waiter = db.Users.Where(user => user.Id == row.SalesWaiterId).Select(user => user.Name).FirstOrDefault()
            }).ToListAsync(token);
        var metrics = new List<DashboardMetric>
        {
            View.Metric("saleCorrectionCount", count),
            View.Metric("salesAdjustment", -(totals?.Sales ?? 0), TableSessionBillingPolicy.Currency),
            View.Metric("commissionAdjustment", -(totals?.Commission ?? 0), TableSessionBillingPolicy.Currency)
        };
        if (request.TableSessionId.HasValue && !request.OrderId.HasValue && !request.SalesWaiterId.HasValue && !HasReceiptFilters(request))
            await AddCorrectedAccountTotalsAsync(scope, request, metrics, token);
        var result = View.Map(count, "restaurantId:number restaurant sessionId:number orderId:number orderItemId:number salesWaiterId:number salesWaiter recordedAt:datetime adjustmentKind:code correctedQuantity:number salesAdjustment:currency commissionRate:number commissionAdjustment:currency",
            rows.Select(row => View.Row($"sale-correction:{row.Id}", row.RestaurantId, row.Restaurant, row.TableSessionId, row.OrderId,
                row.OrderItemId, row.SalesWaiterId, row.Waiter, row.RecordedAtUtc, row.Kind,
                row.Quantity, -row.SalesReduction, row.CommissionRate, -row.CommissionReduction)), metrics.ToArray());
        if (request.Period != DashboardFilterCodes.Period.Year) return result;

        var months = new List<DashboardReportMonth>();
        for (var month = 1; month <= 12; month++)
        {
            var day = new DateOnly(period.From.Year, month, 1);
            var start = SettlementReportPeriodPolicy.Boundary(day, request.DayStartHour ?? 0, period.TimeZone);
            var end = SettlementReportPeriodPolicy.Boundary(day.AddMonths(1), request.DayStartHour ?? 0, period.TimeZone);
            var subtotal = count == 0 ? null : await query.Where(row => row.RecordedAtUtc >= start && row.RecordedAtUtc < end)
                .GroupBy(_ => 1).Select(group => new { Count = group.Count(), Sales = group.Sum(row => row.SalesReduction) })
                .SingleOrDefaultAsync(token);
            months.Add(new(month, subtotal?.Count ?? 0, -(subtotal?.Sales ?? 0), false));
        }
        return result with { Months = months };
    }

    /// <summary>Yalnız tam tarixi nüsxəsi olan, icazəli bağlanmış hesabın ilkin və bütün düzəlişlərdən sonrakı cəmini göstərir.</summary>
    private async Task AddCorrectedAccountTotalsAsync(DashboardScope scope, DashboardReportRequest request,
        List<DashboardMetric> metrics, CancellationToken token)
    {
        var adjustments = await SaleCorrections(scope, request).GroupBy(_ => 1).Select(group => new
        {
            Sales = group.Sum(row => row.SalesReduction), Commission = group.Sum(row => row.CommissionReduction)
        }).SingleOrDefaultAsync(token);
        if (adjustments == null) return;
        var orderStateServed = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Served);
        var orderStateClosed = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Closed);
        var shops = Restaurants(scope).Where(shop => !request.DataRestaurantId.HasValue || shop.Id == request.DataRestaurantId).Select(shop => shop.Id);
        var booked = await db.OrderItems.AsNoTracking().Where(line => line.Order.TableSessionId == request.TableSessionId &&
            shops.Contains(line.Order.RestaurantId) && line.Quantity > line.CancelledQuantity &&
            (line.Order.StatusId == orderStateServed || line.Order.StatusId == orderStateClosed)).GroupBy(_ => 1)
            .Select(group => new
            {
                Incomplete = group.Count(line => !line.CommissionBasisAtServing.HasValue || !line.Order.CommissionAccruedAt.HasValue ||
                    !line.Order.CommissionRatePercent.HasValue),
                Sales = group.Sum(line => line.CommissionBasisAtServing ?? 0),
                Commission = group.Sum(line => (line.CommissionBasisAtServing ?? 0) *
                    (line.Order.CommissionRatePercent ?? 0) * ServiceCommissionPolicy.PercentToRate)
            }).SingleOrDefaultAsync(token);
        if (booked is not { Incomplete: 0 }) return;
        var currency = TableSessionBillingPolicy.Currency;
        metrics.Add(View.Metric("accountOriginalSales", booked.Sales, currency));
        metrics.Add(View.Metric("accountNetSales", booked.Sales - adjustments.Sales, currency));
        metrics.Add(View.Metric("accountOriginalCommission", booked.Commission, currency));
        metrics.Add(View.Metric("accountNetCommission", booked.Commission - adjustments.Commission, currency));
    }

    /// <summary>İlkin satış/faiz metriklərini dəyişmədən yalnız düzəliş baş verən dövrün ayrıca fərqini və xalis yekununu əlavə edir.</summary>
    private async Task<DashboardReportData> AttachClosedSalesAdjustmentsAsync(DashboardScope scope, DashboardPeriod period,
        DashboardReportRequest request, DashboardReportKind kind, DashboardReportData data, CancellationToken token)
    {
        var commission = kind == DashboardReportKind.WaiterCommission;
        var key = commission ? "knownCommissionAmount" : "salesAmount";
        var baseMetric = data.OperationalMetrics?.FirstOrDefault(row => row.Key == key);
        if (baseMetric == null) return data;
        var query = SaleCorrections(scope, request).Where(row => row.RecordedAtUtc >= period.StartUtc && row.RecordedAtUtc < period.EndUtc);
        var reduction = await query.GroupBy(_ => 1)
            .Select(group => (decimal?)group.Sum(row => commission ? row.CommissionReduction : row.SalesReduction)).SingleOrDefaultAsync(token);
        if (!reduction.HasValue) return data;
        var currency = TableSessionBillingPolicy.Currency;
        return data with
        {
            OperationalMetrics = [.. data.OperationalMetrics!,
                View.Metric(commission ? "commissionAdjustment" : "salesAdjustment", -reduction.Value, currency),
                View.Metric(commission ? "netCommissionAmount" : "netSalesAmount", baseMetric.Value - reduction.Value, currency)]
        };
    }
}
