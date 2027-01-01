using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Dashboard;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Domain.Constants;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using View = ECafe.Application.Mappings.DashboardReportDetailMapper;

namespace ECafe.Infrastructure.Repositories.Dashboard;

public sealed partial class DashboardRepository
{
    /// <summary>Cari səhifədən asılı olmadan yalnız icazəli restoranlarda faizi yaranmış tarixi ofisiantları seçimə verir.</summary>
    public async Task<DashboardFinanceFilterOptions> GetWaiterCommissionFilterOptionsAsync(DashboardScope scope, CancellationToken token)
    {
        if (scope.Role is not (RoleCode.Owner or RoleCode.SuperAdmin) || scope.IsTest)
            throw new ForbiddenException(ErrorCode.AccessDenied);
        var waiterIds = CommissionOrders(scope).Select(order => order.CommissionWaiterId!.Value).Distinct();
        var waiters = await db.Users.IgnoreQueryFilters().AsNoTracking().Where(user => waiterIds.Contains(user.Id))
            .OrderBy(user => user.IsDeleted ? null : user.Name).ThenBy(user => user.Id)
            .Select(user => new DashboardActorOption(user.Id, user.IsDeleted ? null : user.Name)).ToListAsync(token);
        return new([], waiters, []);
    }

    /// <summary>Tarixi faiz yazılarını uyğun sessiya və həmin anda qüvvədə olan hesabat hüququ ilə məhdudlaşdırır.</summary>
    private IQueryable<ECafe.Domain.Entities.Order> CommissionOrders(DashboardScope scope)
    {
        if (scope.IsTest) throw new BadRequestException(ErrorCode.DashboardFilterInvalid);
        var restaurants = Restaurants(scope).Select(restaurant => restaurant.Id);
        var orders = db.Orders.AsNoTracking().Where(order => restaurants.Contains(order.RestaurantId) &&
            order.CommissionAccruedAt != null && order.CommissionWaiterId != null && order.CommissionRatePercent != null &&
            order.TableSession != null && order.TableSession.RestaurantId == order.RestaurantId &&
            order.TableSession.TableId == order.TableId && order.TableSession.ClosedAt == order.CommissionAccruedAt);
        if (!scope.RestrictReportHistoryToPackage) return orders;
        var terms = HistoricalReportTerms();
        return orders.Where(order => terms.Any(term => term.RestaurantId == order.RestaurantId &&
            order.CommissionAccruedAt >= (term.PackageActivatedAt ?? term.StartDate) &&
            (term.EndDate == null || order.CommissionAccruedAt < term.EndDate) &&
            (term.SupersededAt == null || order.CommissionAccruedAt < term.SupersededAt) &&
            (term.PackageTerminatedAt == null || order.CommissionAccruedAt < term.PackageTerminatedAt)));
    }

    /// <summary>Bağlanış dövründə yaranmış faizi yalnız saxlanmış təqdimat bazası və dərəcə ilə oxuyur; köhnə satışlara cari faiz tətbiq etmir.</summary>
    private async Task<DashboardReportData> ReadWaiterCommissionReportAsync(DashboardScope scope, DashboardPeriod period,
        DashboardReportRequest request, bool export, CancellationToken token)
    {
        var orders = CommissionOrders(scope)
            .Where(order => order.CommissionAccruedAt >= period.StartUtc && order.CommissionAccruedAt < period.EndUtc);
        if (request.SalesWaiterId.HasValue) orders = orders.Where(order => order.CommissionWaiterId == request.SalesWaiterId);
        var frozenLines = db.OrderItems.IgnoreQueryFilters().AsNoTracking().Where(line => line.CommissionBasisAtServing.HasValue);
        var query = orders.Where(order => frozenLines.Any(line => line.OrderId == order.Id)).Select(order => new
        {
            order.Id, order.RestaurantId, order.TableSessionId, order.CommissionWaiterId,
            order.ServedAt, AccruedAt = order.CommissionAccruedAt!.Value, Rate = order.CommissionRatePercent!.Value,
            Basis = frozenLines.Where(line => line.OrderId == order.Id).Sum(line => line.CommissionBasisAtServing!.Value)
        });

        var totals = await query.GroupBy(_ => 1).Select(group => new
        {
            Count = group.Count(),
            Basis = group.Sum(row => row.Basis),
            Amount = group.Sum(row => row.Basis * row.Rate * ServiceCommissionPolicy.PercentToRate)
        }).SingleOrDefaultAsync(token);
        var count = totals?.Count ?? 0;
        var page = ReportPage(count, request.PageIndex, export);
        var rows = await query.OrderByDescending(row => row.AccruedAt).ThenBy(row => row.Id).Skip(page.Skip).Take(page.Take)
            .Select(row => new
            {
                row.Id, row.RestaurantId, row.TableSessionId, row.CommissionWaiterId, row.ServedAt, row.AccruedAt, row.Rate, row.Basis,
                Restaurant = db.Restaurants.Where(restaurant => restaurant.Id == row.RestaurantId).Select(restaurant => restaurant.Name).First(),
                Waiter = db.Users.Where(user => user.Id == row.CommissionWaiterId).Select(user => user.Name).FirstOrDefault()
            }).ToListAsync(token);
        var result = View.Map(count,
            "restaurantId:number restaurant sessionId:number orderId:number salesWaiterId:number salesWaiter servedAt:datetime commissionAccruedAt:datetime commissionBasis:currency commissionRate:number feeAmount:currency",
            rows.Select(row => View.Row($"commission:{row.Id}", row.RestaurantId, row.Restaurant, row.TableSessionId, row.Id,
                row.CommissionWaiterId, row.Waiter, row.ServedAt, row.AccruedAt, row.Basis, row.Rate,
                row.Basis * row.Rate * ServiceCommissionPolicy.PercentToRate)),
            View.Metric("commissionOrders", count), View.Metric("commissionBasis", totals?.Basis ?? 0, TableSessionBillingPolicy.Currency),
            View.Metric("knownCommissionAmount", totals?.Amount ?? 0, TableSessionBillingPolicy.Currency));
        if (request.Period != DashboardFilterCodes.Period.Year || count == 0)
            return request.Period == DashboardFilterCodes.Period.Year
                ? result with { Months = Enumerable.Range(1, 12).Select(month => new DashboardReportMonth(month, 0, 0, false)).ToArray() }
                : result;

        var months = new List<DashboardReportMonth>();
        for (var month = 1; month <= 12; month++)
        {
            var day = new DateOnly(period.From.Year, month, 1);
            var start = SettlementReportPeriodPolicy.Boundary(day, request.DayStartHour ?? 0, period.TimeZone);
            var end = SettlementReportPeriodPolicy.Boundary(day.AddMonths(1), request.DayStartHour ?? 0, period.TimeZone);
            var sum = await query.Where(row => row.AccruedAt >= start && row.AccruedAt < end).GroupBy(_ => 1)
                .Select(group => new { Orders = group.Count(), Fees = group.Sum(row => row.Basis * row.Rate * ServiceCommissionPolicy.PercentToRate) })
                .SingleOrDefaultAsync(token);
            months.Add(new(month, sum?.Orders ?? 0, sum?.Fees ?? 0, false));
        }
        return result with { Months = months };
    }
}
