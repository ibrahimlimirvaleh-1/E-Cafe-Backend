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
    /// <summary>Top/least 10-u dövr üzrə, heç satılmayan məhsulu isə yalnız oxumağa icazəli bütün tarix üzrə hesablayır.</summary>
    private async Task<DashboardReportData> ReadProductSalesReportAsync(DashboardScope scope, DashboardPeriod period, DashboardReportRequest request,
        int pageIndex, bool export, CancellationToken token)
    {
        var ids = Restaurants(scope).Select(row => row.Id);
        var served = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Served);
        var closed = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Closed);
        var history = db.OrderItems.AsNoTracking().Where(line => ids.Contains(line.Order.RestaurantId) && !line.Order.IsDeleted &&
            line.Order.Table.RestaurantId == line.Order.RestaurantId && line.Order.ServedAt != null &&
            (line.Order.StatusId == served || line.Order.StatusId == closed) && line.Quantity > line.CancelledQuantity);
        if (scope.RestrictReportHistoryToPackage)
        {
            var terms = HistoricalReportTerms();
            history = history.Where(line => terms.Any(term => term.RestaurantId == line.Order.RestaurantId &&
                line.Order.ServedAt >= (term.PackageActivatedAt ?? term.StartDate) &&
                (term.EndDate == null || line.Order.ServedAt < term.EndDate) &&
                (term.SupersededAt == null || line.Order.ServedAt < term.SupersededAt) &&
                (term.PackageTerminatedAt == null || line.Order.ServedAt < term.PackageTerminatedAt)));
        }
        var lines = history.Where(line => line.Order.ServedAt >= period.StartUtc && line.Order.ServedAt < period.EndUtc);
        var grouped = lines.GroupBy(line => new { line.Order.RestaurantId, line.ItemId }).Select(group => new
        {
            group.Key.RestaurantId, group.Key.ItemId, Quantity = group.Sum(line => line.Quantity - line.CancelledQuantity),
            Amount = group.Sum(line => line.LineTotal), LastLineId = group.Max(line => line.Id)
        });
        var products = grouped.Select(row => new { row.ItemId,
            Name = db.OrderItems.Where(line => line.Id == row.LastLineId).Select(line => line.NameSnapshot).First(), row.Quantity, row.Amount });
        var topRows = await products.OrderByDescending(row => row.Quantity).ThenBy(row => row.ItemId).Take(10).ToListAsync(token);
        var leastRows = await products.OrderBy(row => row.Quantity).ThenBy(row => row.ItemId).Take(10).ToListAsync(token);
        var top = topRows.Select(row => new DashboardProductRank(row.ItemId, row.Name, row.Quantity, row.Amount)).ToArray();
        var least = leastRows.Select(row => new DashboardProductRank(row.ItemId, row.Name, row.Quantity, row.Amount)).ToArray();
        var unsold = db.Items.AsNoTracking().Where(item => ids.Contains(item.RestaurantId) &&
            !history.Any(line => line.ItemId == item.Id && line.Order.RestaurantId == item.RestaurantId));
        var neverSold = await unsold.CountAsync(token);
        DashboardReportData result;
        if (request.ProductView == DashboardFilterCodes.ProductView.NeverSold)
        {
            var page = ReportPage(neverSold, pageIndex, export);
            var rows = await unsold.OrderBy(item => item.RestaurantId).ThenBy(item => item.Name).ThenBy(item => item.Id)
                .Skip(page.Skip).Take(page.Take).Select(item => new { item.Id, Restaurant = item.Restaurant.Name, item.Name, item.IsActive }).ToListAsync(token);
            result = View.Map(neverSold, "itemId:number restaurant product active:code", rows.Select(row =>
                View.Row(row.Id.ToString(), row.Id, row.Restaurant, row.Name, row.IsActive)), View.Metric("neverSoldProducts", neverSold));
        }
        else
        {
            var count = await grouped.CountAsync(token);
            var page = ReportPage(count, pageIndex, export);
            var rows = await products.OrderByDescending(row => row.Quantity).ThenBy(row => row.ItemId).Skip(page.Skip).Take(page.Take).ToListAsync(token);
            var sum = await grouped.GroupBy(_ => 1).Select(group => new { Quantity = group.Sum(row => row.Quantity), Amount = group.Sum(row => row.Amount) }).SingleOrDefaultAsync(token);
            result = View.Map(count, "itemId:number product servedQuantity:number salesAmount:currency", rows.Select(row =>
                View.Row(row.ItemId.ToString(), row.ItemId, row.Name, row.Quantity, row.Amount)), View.Metric("soldProducts", count),
                View.Metric("servedUnits", sum?.Quantity ?? 0), View.Metric("salesAmount", sum?.Amount ?? 0, TableSessionBillingPolicy.Currency), View.Metric("neverSoldProducts", neverSold));
            if (request.Period == DashboardFilterCodes.Period.Year)
            {
                var months = new List<DashboardReportMonth>();
                for (var month = 1; month <= 12; month++)
                {
                    var day = new DateOnly(period.From.Year, month, 1);
                    var start = SettlementReportPeriodPolicy.Boundary(day, request.DayStartHour ?? 0, period.TimeZone);
                    var end = SettlementReportPeriodPolicy.Boundary(day.AddMonths(1), request.DayStartHour ?? 0, period.TimeZone);
                    var aggregate = await lines.Where(line => line.Order.ServedAt >= start && line.Order.ServedAt < end).GroupBy(_ => 1)
                        .Select(group => new { Quantity = group.Sum(line => line.Quantity - line.CancelledQuantity), Amount = group.Sum(line => line.LineTotal) }).SingleOrDefaultAsync(token);
                    months.Add(new(month, aggregate?.Quantity ?? 0, aggregate?.Amount ?? 0, false));
                }
                result = result with { Months = months };
            }
        }
        return result with { ProductRanks = new(top, least, neverSold) };
    }
}
