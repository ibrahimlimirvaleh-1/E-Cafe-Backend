using System.Data;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Dashboard;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Domain.Entities;
using ECafe.Domain.Constants;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using View = ECafe.Application.Mappings.DashboardReportDetailMapper;

namespace ECafe.Infrastructure.Repositories.Dashboard;

public sealed partial class DashboardRepository
{
    /// <summary>Maliyyə filtrini read-only sabit DB snapshot-ında hesablayır; yeni növləri menecerə açmır.</summary>
    public async Task<DashboardReportData> GetFinanceReportAsync(DashboardScope scope, DashboardPeriod period, DashboardReportKind kind,
        DashboardReportRequest request, bool export, CancellationToken token)
    {
        if (scope.Role is not (RoleCode.Owner or RoleCode.SuperAdmin))
            throw new ForbiddenException(ErrorCode.AccessDenied);
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token) : null;
        await db.SetCurrentTransactionReadOnlyAsync(token);
        var result = kind switch
        {
            DashboardReportKind.Sales => await ReadSalesReportAsync(scope, period, request, request.PageIndex, export, token),
            DashboardReportKind.AccountSales or DashboardReportKind.ProductProfit or DashboardReportKind.WaiterSales
                => await ReadSalesSummaryReportAsync(scope, period, kind, request, export, token),
            DashboardReportKind.WaiterCommission => await ReadWaiterCommissionReportAsync(scope, period, request, export, token),
            DashboardReportKind.SalesCorrections => await ReadSalesCorrectionsReportAsync(scope, period, request, export, token),
            DashboardReportKind.Purchases => await ReadPurchaseReportAsync(scope, period, request, request.PageIndex, export, token),
            DashboardReportKind.Production => await ReadProductionReportAsync(scope, period, request, request.PageIndex, export, token),
            DashboardReportKind.ProductSales => await ReadProductSalesReportAsync(scope, period, request, request.PageIndex, export, token),
            DashboardReportKind.Payments => await ReadPaymentReportAsync(scope, period, request.PaymentEvent, request.PageIndex, export, token, request),
            _ => throw new BadRequestException(ErrorCode.DashboardFilterInvalid)
        };
        if (!scope.IsTest &&
            kind is (DashboardReportKind.Sales or DashboardReportKind.AccountSales or DashboardReportKind.WaiterSales or DashboardReportKind.WaiterCommission))
            result = await AttachClosedSalesAdjustmentsAsync(scope, period, request, kind, result, token);
        if (transaction != null) await transaction.CommitAsync(token);
        return result;
    }

    /// <summary>Üsul və ilkin qeydçini eyni uğurlu payment-də, satış ofisiantını isə həmin ödənişlə bağlı təqdim edilmiş sifarişdə süzür.</summary>
    private IQueryable<Payment> FilterReceiptRows(DashboardScope scope, DashboardReportRequest request)
    {
        var query = Receipts(scope).Where(row =>
            (!request.PaymentMethodId.HasValue || row.PaymentMethodId == request.PaymentMethodId) &&
            (!request.PaymentRecorderId.HasValue || row.CreatedByUserId == request.PaymentRecorderId));
        if (!request.SalesWaiterId.HasValue) return query;

        var served = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Served);
        var closed = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Closed);
        return query.Where(payment => db.Orders.Any(order => order.RestaurantId == payment.RestaurantId &&
            order.WaiterUserId == request.SalesWaiterId && order.ServedAt != null && (order.StatusId == served || order.StatusId == closed) &&
            (payment.OrderId != null && payment.OrderId == order.Id || payment.TableSessionId != null && payment.TableSessionId == order.TableSessionId)));
    }

    /// <summary>Satış və düzəliş üçün eyni restoran, sifariş və ya sessiya qəbzinə uyğun sifarişləri tapır.</summary>
    private IQueryable<int> OrdersWithMatchingReceipt(DashboardScope scope, DashboardReportRequest request)
    {
        var receipts = FilterReceiptRows(scope, request);
        return db.Orders.Where(order => receipts.Any(payment => payment.RestaurantId == order.RestaurantId &&
            (payment.OrderId == order.Id || payment.TableSessionId != null && payment.TableSessionId == order.TableSessionId)))
            .Select(order => order.Id);
    }

    /// <summary>Hesabatın qəbz üsulu və ya ilkin qeydçiyə görə məhdudlaşdırıldığını bildirir.</summary>
    private static bool HasReceiptFilters(DashboardReportRequest request)
        => request.PaymentMethodId.HasValue || request.PaymentRecorderId.HasValue;

    /// <summary>Satışı yalnız təqdim vaxtında və tarixi sətir qiyməti ilə sayır; çatışmayan maya üçün ümumi qazanc/marja uydurmur.</summary>
    private async Task<DashboardReportData> ReadSalesReportAsync(DashboardScope scope, DashboardPeriod period, DashboardReportRequest request,
        int pageIndex, bool export, CancellationToken token)
    {
        var lines = SummarySalesLines(scope, period, request);
        var query = lines.Select(line => new { line.Id, line.OrderId, line.Order.RestaurantId, Restaurant = line.Order.Restaurant.Name, line.NameSnapshot,
            At = line.Order.ServedAt, line.Order.WaiterUserId, Quantity = line.Quantity - line.CancelledQuantity, Amount = line.LineTotal,
            line.Order.TableSessionId, Waiter = db.Users.Where(user => user.Id == line.Order.WaiterUserId).Select(user => user.Name).FirstOrDefault(),
            Cost = line.IngredientCostSnapshot, Known = line.IngredientCostSnapshot != null && line.IngredientCostSnapshot >= 0 &&
                line.ConsumedQuantitySnapshot == line.Quantity - line.CancelledQuantity });
        var totals = await query.GroupBy(_ => 1).Select(group => new { Count = group.Count(), Quantity = group.Sum(row => row.Quantity),
            Sales = group.Sum(row => row.Amount), Cost = group.Sum(row => row.Known ? row.Cost ?? 0 : 0),
            Missing = group.Count(row => !row.Known) }).SingleOrDefaultAsync(token);
        var count = totals?.Count ?? 0;
        var page = ReportPage(count, pageIndex, export);
        var rows = await query.OrderByDescending(row => row.At).ThenByDescending(row => row.OrderId).ThenBy(row => row.Id)
            .Skip(page.Skip).Take(page.Take).ToListAsync(token);
        var receipts = await SalesReceiptLabelsAsync(scope, rows.Select(row => (row.OrderId, row.TableSessionId, row.RestaurantId)).ToArray(), token);
        var metrics = new List<DashboardMetric> { View.Metric("salesRows", count), View.Metric("servedUnits", totals?.Quantity ?? 0),
            View.Metric("salesAmount", totals?.Sales ?? 0, TableSessionBillingPolicy.Currency), View.Metric("incompleteCostRows", totals?.Missing ?? 0) };
        if (totals is { Missing: 0 })
        {
            metrics.Add(View.Metric("ingredientCost", totals.Cost, TableSessionBillingPolicy.Currency));
            metrics.Add(View.Metric("grossProfit", totals.Sales - totals.Cost, TableSessionBillingPolicy.Currency));
            if (totals.Sales > 0) metrics.Add(View.Metric("grossMargin", InventoryCostPolicy.RoundAmount((totals.Sales - totals.Cost) / totals.Sales * 100), "percent"));
        }
        var result = View.Map(count, "orderId:number restaurant servedAt:datetime salesWaiterId:number product servedQuantity:number salesAmount:currency ingredientCost:currency grossProfit:currency grossMargin:number sessionId:number salesWaiter paymentMethodIds paymentRecorderIds", rows.Select(row =>
            View.Row(row.Id.ToString(), row.OrderId, row.Restaurant, row.At, row.WaiterUserId, row.NameSnapshot, row.Quantity, row.Amount,
                row.Known ? row.Cost : null, row.Known ? row.Amount - row.Cost : null,
                row.Known && row.Amount > 0 ? InventoryCostPolicy.RoundAmount((row.Amount - row.Cost!.Value) / row.Amount * 100) : (decimal?)null,
                row.TableSessionId, row.Waiter, receipts[row.OrderId].Methods, receipts[row.OrderId].Recorders)), metrics.ToArray());
        if (request.Period == DashboardFilterCodes.Period.Year)
        {
            var months = new List<DashboardReportMonth>();
            for (var month = 1; month <= 12; month++)
            {
                var day = new DateOnly(period.From.Year, month, 1);
                var start = SettlementReportPeriodPolicy.Boundary(day, request.DayStartHour ?? 0, period.TimeZone);
                var end = SettlementReportPeriodPolicy.Boundary(day.AddMonths(1), request.DayStartHour ?? 0, period.TimeZone);
                var sum = await query.Where(row => row.At >= start && row.At < end).GroupBy(_ => 1)
                    .Select(group => new { Quantity = group.Sum(row => row.Quantity), Amount = group.Sum(row => row.Amount) }).SingleOrDefaultAsync(token);
                months.Add(new(month, sum?.Quantity ?? 0, sum?.Amount ?? 0, false));
            }
            result = result with { Months = months };
        }
        return result;
    }
}
