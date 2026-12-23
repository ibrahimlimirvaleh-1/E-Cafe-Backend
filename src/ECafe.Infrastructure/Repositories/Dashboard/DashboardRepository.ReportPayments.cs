using ECafe.Domain.Constants;
using ECafe.Domain.Enums;
using ECafe.Application.DTOs.Dashboard;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Repositories.Dashboard;

public sealed partial class DashboardRepository
{
    /// <summary>Daxilolma və tamamlanmış refund hadisələrini öz tarixlərində birləşdirir; eyni mənbə ödənişini iki daxilolma kimi saymır.</summary>
    private async Task<DashboardReportData> ReadPaymentReportAsync(DashboardScope scope, DashboardPeriod period,
        string paymentEvent, int pageIndex, bool export, CancellationToken cancellationToken, DashboardReportRequest? filters = null)
    {
        var source = filters == null ? Receipts(scope) : FilterReceiptRows(scope, filters);
        var receipts = source.Where(payment => payment.PaidAt >= period.StartUtc && payment.PaidAt < period.EndUtc)
            .Select(payment => new
            {
                payment.Id, Event = DashboardFilterCodes.PaymentEvent.Receipt, payment.RestaurantId, RestaurantName = payment.Restaurant.Name,
                OccurredAtUtc = payment.PaidAt!.Value, payment.Amount, Purpose = payment.ReservationId != null ? "deposit" :
                    payment.TableSessionId != null ? "session" : payment.OrderId != null ? "order" : "other",
                payment.ReservationId, payment.TableSessionId, StatusId = payment.PaymentStatusId, payment.IsTest,
                SourcePaymentId = payment.Id, payment.PaymentMethodId, RecordedByUserId = payment.CreatedByUserId
            });
        var refundSource = Refunds(scope);
        if (filters != null) refundSource = refundSource.Where(refund => source.Any(payment => payment.Id == refund.SourcePaymentId));
        var refunds = refundSource.Where(refund => refund.RefundedAt >= period.StartUtc && refund.RefundedAt < period.EndUtc)
            .Select(refund => new
            {
                refund.Id, Event = DashboardFilterCodes.PaymentEvent.Refund, refund.Reservation.RestaurantId, RestaurantName = refund.Reservation.Restaurant.Name,
                OccurredAtUtc = refund.RefundedAt!.Value, refund.Amount, Purpose = "deposit",
                ReservationId = (int?)refund.ReservationId, refund.SourcePayment!.TableSessionId, refund.StatusId, refund.SourcePayment.IsTest,
                SourcePaymentId = refund.SourcePayment.Id, refund.SourcePayment.PaymentMethodId, RecordedByUserId = refund.SourcePayment.CreatedByUserId
            });
        var query = receipts.Concat(refunds);
        if (paymentEvent != DashboardFilterCodes.PaymentEvent.All) query = query.Where(row => row.Event == paymentEvent);
        var totals = await query.GroupBy(_ => 1).Select(group => new DashboardReportTotals
        {
            RowCount = group.Count(), ReceiptCount = group.Count(row => row.Event == DashboardFilterCodes.PaymentEvent.Receipt),
            RefundCount = group.Count(row => row.Event == DashboardFilterCodes.PaymentEvent.Refund),
            CollectedAmount = group.Sum(row => row.Event == DashboardFilterCodes.PaymentEvent.Receipt ? row.Amount : 0),
            RefundedAmount = group.Sum(row => row.Event == DashboardFilterCodes.PaymentEvent.Refund ? row.Amount : 0)
        }).SingleOrDefaultAsync(cancellationToken) ?? new DashboardReportTotals();
        var page = ReportPage(totals.RowCount, pageIndex, export);
        var rows = await query.OrderByDescending(row => row.OccurredAtUtc).ThenBy(row => row.Event).ThenByDescending(row => row.Id)
            .Skip(page.Skip).Take(page.Take).ToListAsync(cancellationToken);
        var sourceIds = rows.Select(row => row.SourcePaymentId).Distinct().ToArray();
        var served = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)ECafe.Domain.Enums.OrderStatus.Served);
        var closed = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)ECafe.Domain.Enums.OrderStatus.Closed);
        var waiters = await (from payment in db.Payments.AsNoTracking().Where(payment => sourceIds.Contains(payment.Id))
                             from order in db.Orders.AsNoTracking().Where(order => order.RestaurantId == payment.RestaurantId &&
                                 order.ServedAt != null && (order.StatusId == served || order.StatusId == closed) && order.WaiterUserId != null &&
                                 (payment.OrderId == order.Id || payment.TableSessionId != null && payment.TableSessionId == order.TableSessionId))
                             select new { payment.Id, WaiterId = order.WaiterUserId!.Value }).Distinct().ToListAsync(cancellationToken);
        var result = rows.Select(row => new DashboardPaymentReportRow(row.Id, row.Event,
            row.RestaurantId, row.RestaurantName, row.OccurredAtUtc, row.Amount, row.Purpose, row.ReservationId, row.TableSessionId, row.StatusId, row.IsTest)
            { PaymentMethodId = row.PaymentMethodId, RecordedByUserId = row.RecordedByUserId,
                SalesWaiterUserIds = waiters.Where(waiter => waiter.Id == row.SourcePaymentId).Select(waiter => waiter.WaiterId).Order().ToArray() }).ToArray();
        return new(totals, [], [], result);
    }
}
