using ECafe.Application.DTOs.Dashboard;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Domain.Constants;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using View = ECafe.Application.Mappings.DashboardReportDetailMapper;

namespace ECafe.Infrastructure.Repositories.Dashboard;

public sealed partial class DashboardRepository
{
    /// <summary>Eyni kanonik təqdim edilmiş sətirləri hesab, məhsul və ya satış ofisiantı üzrə SQL-də qruplaşdırır; cari səhifədən yekun hesablamır.</summary>
    private async Task<DashboardReportData> ReadSalesSummaryReportAsync(DashboardScope scope, DashboardPeriod period,
        DashboardReportKind kind, DashboardReportRequest request, bool export, CancellationToken token)
    {
        var lines = SummarySalesLines(scope, period, request);
        var account = kind == DashboardReportKind.AccountSales;
        var product = kind == DashboardReportKind.ProductProfit;
        var grouped = lines.GroupBy(line => new { line.Order.RestaurantId,
            Key = account ? line.Order.TableSessionId ?? -line.OrderId : product ? line.ItemId : line.Order.WaiterUserId ?? 0 });
        var query = grouped.Select(group => new { group.Key.RestaurantId, group.Key.Key,
            LastLineId = group.Max(line => line.Id),
            Quantity = group.Sum(line => line.Quantity - line.CancelledQuantity), Sales = group.Sum(line => line.LineTotal),
            Accounts = group.Select(line => line.Order.TableSessionId ?? -line.OrderId).Distinct().Count(),
            Orders = group.Select(line => line.OrderId).Distinct().Count(),
            Missing = group.Count(line => line.IngredientCostSnapshot == null || line.IngredientCostSnapshot < 0 ||
                line.ConsumedQuantitySnapshot != line.Quantity - line.CancelledQuantity),
            Cost = group.Sum(line => line.IngredientCostSnapshot ?? 0) });
        var totals = await query.GroupBy(_ => 1).Select(group => new { Rows = group.Count(), Sales = group.Sum(row => row.Sales),
            Quantity = group.Sum(row => row.Quantity), Cost = group.Sum(row => row.Cost), Missing = group.Sum(row => row.Missing) }).SingleOrDefaultAsync(token);
        var page = ReportPage(totals?.Rows ?? 0, request.PageIndex, export);
        var rows = await query.OrderBy(row => row.RestaurantId).ThenBy(row => row.Key).Skip(page.Skip).Take(page.Take)
            .Select(row => new { row.RestaurantId, row.Key, row.Sales, row.Quantity, row.Cost, row.Missing, row.Accounts, row.Orders,
                Restaurant = db.Restaurants.Where(restaurant => restaurant.Id == row.RestaurantId).Select(restaurant => restaurant.Name).First(),
                Name = product ? db.OrderItems.Where(line => line.Id == row.LastLineId).Select(line => line.NameSnapshot).First() :
                    account ? null : db.Users.Where(user => user.Id == row.Key).Select(user => user.Name).FirstOrDefault() }).ToListAsync(token);
        var receipts = account ? await AccountReceiptLabelsAsync(scope, lines,
            rows.Select(row => (row.RestaurantId, row.Key)).ToArray(), token) : null;
        var metrics = new List<DashboardMetric> { View.Metric("salesGroups", totals?.Rows ?? 0),
            View.Metric("salesAmount", totals?.Sales ?? 0, TableSessionBillingPolicy.Currency),
            View.Metric("servedUnits", totals?.Quantity ?? 0), View.Metric("incompleteCostRows", totals?.Missing ?? 0) };
        if (totals is { Missing: 0 })
        {
            metrics.Add(View.Metric("ingredientCost", totals.Cost, TableSessionBillingPolicy.Currency));
            metrics.Add(View.Metric("grossProfit", totals.Sales - totals.Cost, TableSessionBillingPolicy.Currency));
            if (totals.Sales > 0) metrics.Add(View.Metric("grossMargin", InventoryCostPolicy.RoundAmount((totals.Sales - totals.Cost) / totals.Sales * 100), "percent"));
        }
        var columns = account ? "restaurantId:number restaurant sessionId:number orderId:number orderCount:number servedQuantity:number salesAmount:currency ingredientCost:currency grossProfit:currency grossMargin:number paymentMethodIds paymentRecorderIds" :
            product ? "restaurantId:number restaurant itemId:number product accountCount:number orderCount:number servedQuantity:number salesAmount:currency ingredientCost:currency grossProfit:currency grossMargin:number" :
            "restaurantId:number restaurant salesWaiterId:number salesWaiter accountCount:number orderCount:number servedQuantity:number salesAmount:currency feeAmount:currency";
        // Hər qrupun maya natamamlığı yalnız öz nəticəsinə təsir edir; fee tarixçəsi yoxdursa null qalır.
        var result = View.Map(totals?.Rows ?? 0, columns, rows.Select(row =>
        {
            var cost = row.Missing == 0 ? (decimal?)row.Cost : null;
            var profit = cost.HasValue ? row.Sales - cost : null;
            var margin = cost.HasValue && row.Sales > 0 ? InventoryCostPolicy.RoundAmount(profit!.Value / row.Sales * 100) : (decimal?)null;
            if (account)
            {
                var labels = receipts!.GetValueOrDefault((row.RestaurantId, row.Key), (Methods: "", Recorders: ""));
                return View.Row($"{row.RestaurantId}:{row.Key}", row.RestaurantId, row.Restaurant,
                    row.Key > 0 ? row.Key : (int?)null, row.Key < 0 ? -row.Key : (int?)null,
                    row.Orders, row.Quantity, row.Sales, cost, profit, margin, labels.Methods, labels.Recorders);
            }
            if (product) return View.Row($"{row.RestaurantId}:{row.Key}", row.RestaurantId, row.Restaurant, row.Key, row.Name,
                row.Accounts, row.Orders, row.Quantity, row.Sales, cost, profit, margin);
            return View.Row($"{row.RestaurantId}:{row.Key}", row.RestaurantId, row.Restaurant, row.Key == 0 ? (int?)null : row.Key,
                row.Name, row.Accounts, row.Orders, row.Quantity, row.Sales, null);
        }), metrics.ToArray());
        if (request.Period == DashboardFilterCodes.Period.Year)
        {
            var months = new List<DashboardReportMonth>();
            for (var month = 1; month <= 12; month++)
            {
                var day = new DateOnly(period.From.Year, month, 1);
                var start = SettlementReportPeriodPolicy.Boundary(day, request.DayStartHour ?? 0, period.TimeZone);
                var end = SettlementReportPeriodPolicy.Boundary(day.AddMonths(1), request.DayStartHour ?? 0, period.TimeZone);
                var sum = await lines.Where(line => line.Order.ServedAt >= start && line.Order.ServedAt < end).GroupBy(_ => 1)
                    .Select(group => new { Quantity = group.Sum(line => line.Quantity - line.CancelledQuantity), Sales = group.Sum(line => line.LineTotal) }).SingleOrDefaultAsync(token);
                months.Add(new(month, sum?.Quantity ?? 0, sum?.Sales ?? 0, false));
            }
            result = result with { Months = months };
        }
        return result;
    }

    /// <summary>Səhifədəki hesabların sessiya qəbzlərini və filtrə daxil olan bütün sifariş qəbzlərini ayrıca toplayır; satış yekununa qoşmur.</summary>
    private async Task<Dictionary<(int RestaurantId, int Key), (string Methods, string Recorders)>> AccountReceiptLabelsAsync(
        DashboardScope scope, IQueryable<OrderItem> lines, IReadOnlyList<(int RestaurantId, int Key)> accounts, CancellationToken token)
    {
        if (accounts.Count == 0) return new();

        var sessionIds = accounts.Where(row => row.Key > 0).Select(row => row.Key).ToArray();
        var legacyOrderIds = accounts.Where(row => row.Key < 0).Select(row => -row.Key).ToArray();
        var receipts = Receipts(scope);
        var sessionLinks = receipts.Where(payment => payment.TableSessionId.HasValue && sessionIds.Contains(payment.TableSessionId.Value))
            .Select(payment => new { payment.RestaurantId, Key = payment.TableSessionId!.Value, payment.PaymentMethodId, payment.CreatedByUserId });
        var saleOrders = lines.Where(line => line.Order.TableSessionId.HasValue
                ? sessionIds.Contains(line.Order.TableSessionId.Value) : legacyOrderIds.Contains(line.OrderId))
            .Select(line => new { line.OrderId, line.Order.RestaurantId, Key = line.Order.TableSessionId ?? -line.OrderId }).Distinct();
        var orderLinks = from payment in receipts
                         join order in saleOrders on new { payment.RestaurantId, payment.OrderId }
                             equals new { order.RestaurantId, OrderId = (int?)order.OrderId }
                         select new { payment.RestaurantId, order.Key, payment.PaymentMethodId, payment.CreatedByUserId };
        var links = await sessionLinks.Union(orderLinks).ToListAsync(token);
        return links.GroupBy(link => (link.RestaurantId, link.Key)).ToDictionary(group => group.Key, group =>
            ReceiptLabels(group.Select(link => link.PaymentMethodId), group.Select(link => link.CreatedByUserId)));
    }

    /// <summary>Restoran scope-u, təqdim vaxtı və ayrıca üsul/ofisiant/qeydçi filtrlərini detallarla eyni qaydada tətbiq edir.</summary>
    private IQueryable<OrderItem> SummarySalesLines(DashboardScope scope, DashboardPeriod period, DashboardReportRequest request)
    {
        var ids = Restaurants(scope).Where(row => !request.DataRestaurantId.HasValue || row.Id == request.DataRestaurantId).Select(row => row.Id);
        var served = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Served);
        var closed = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Closed);
        var lines = db.OrderItems.AsNoTracking().Where(line => ids.Contains(line.Order.RestaurantId) && !line.Order.IsDeleted &&
            line.Order.Table.RestaurantId == line.Order.RestaurantId && line.Quantity > line.CancelledQuantity && line.CancelledQuantity >= 0 &&
            line.Order.ServedAt >= period.StartUtc && line.Order.ServedAt < period.EndUtc && (line.Order.StatusId == served || line.Order.StatusId == closed));
        if (request.TableSessionId.HasValue) lines = lines.Where(line => line.Order.TableSessionId == request.TableSessionId);
        if (request.OrderId.HasValue) lines = lines.Where(line => line.OrderId == request.OrderId);
        if (request.ItemId.HasValue) lines = lines.Where(line => line.ItemId == request.ItemId);
        if (request.SalesWaiterId.HasValue) lines = lines.Where(line => line.Order.WaiterUserId == request.SalesWaiterId);
        if (!HasReceiptFilters(request)) return lines;
        var matchingOrders = OrdersWithMatchingReceipt(scope, request);
        return lines.Where(line => matchingOrders.Contains(line.OrderId));
    }

    /// <summary>Səhifədəki hesabların faktiki üsul və qeydçi ID-lərini bir distinct projection ilə oxuyur; payment join-i satış sətirlərini çoxaltmır.</summary>
    private async Task<Dictionary<int, (string Methods, string Recorders)>> SalesReceiptLabelsAsync(DashboardScope scope,
        IReadOnlyList<(int OrderId, int? SessionId, int RestaurantId)> rows, CancellationToken token)
    {
        var orderIds = rows.Select(row => row.OrderId).Distinct().ToArray();
        var sessionIds = rows.Where(row => row.SessionId.HasValue).Select(row => row.SessionId!.Value).Distinct().ToArray();
        var links = await Receipts(scope).Where(payment => payment.OrderId != null && orderIds.Contains(payment.OrderId.Value) ||
                payment.TableSessionId != null && sessionIds.Contains(payment.TableSessionId.Value))
            .Select(payment => new { payment.RestaurantId, payment.OrderId, payment.TableSessionId, payment.PaymentMethodId, payment.CreatedByUserId })
            .Distinct().ToListAsync(token);
        return rows.GroupBy(row => row.OrderId).ToDictionary(group => group.Key, group =>
        {
            // Original payment qeydçisi satışın ofisiantını əvəz etmir; bütün üsullar bölüşdürülməmiş aidiyyət kimi təqdim edilir.
            var row = group.First();
            var matches = links.Where(link => link.RestaurantId == row.RestaurantId && (link.OrderId == row.OrderId ||
                row.SessionId.HasValue && link.TableSessionId == row.SessionId));
            return ReceiptLabels(matches.Select(link => link.PaymentMethodId), matches.Select(link => link.CreatedByUserId));
        });
    }

    /// <summary>Hesabat və CSV üçün üsul və müəllif ID-lərini sabit sıralı, təkrarsız mətnə çevirir.</summary>
    private static (string Methods, string Recorders) ReceiptLabels(IEnumerable<int> methods, IEnumerable<int?> recorders)
        => (string.Join(';', methods.Distinct().Order()),
            string.Join(';', recorders.OfType<int>().Distinct().Order()));
}
