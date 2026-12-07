using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using StatusType = ECafe.Domain.Enums.StatusType;

namespace ECafe.Application.Services.Payments;

public static class OrderRefundEligibilityPolicy
{
    /// <summary>Snapshot və ledger limitlərini yoxlayaraq refund uyğunluğunu hesablayır; HTTP/DTO, DB yazısı və adapter çağırışı etmir.</summary>
    public static OrderRefundPaymentAssessment Assess(int orderId, Payment payment, IReadOnlyList<OrderRefund> ledger,
        bool simulationEnabled, bool gatewayIsTest, string gatewayName)
    {
        var balance = OrderRefundPolicy.Balance(payment, ledger);
        var snapshot = OrderPaymentSnapshotPolicy.Read(payment);
        var lines = snapshot == null ? [] : OrderRefundPolicy.Lines(payment, snapshot, ledger)
            .Where(line => line.Paid.OrderId == orderId).ToList();
        // Hesablanmış balansı və sətirləri dəyişmədən bloklama səbəbini qaytarır.
        OrderRefundPaymentAssessment Blocked(string code) => new(balance, lines, code);

        if (!simulationEnabled) return Blocked(OrderRefundCodes.PaymentsDisabled);
        if (payment.PaymentMethodId != StatusIds.Build(StatusType.PaymentMethod, (int)PaymentMethod.Online))
            return Blocked(OrderRefundCodes.UnsupportedMethod);
        if (!payment.IsTest || !gatewayIsTest || payment.ProviderName != gatewayName)
            return Blocked(OrderRefundCodes.LiveRefundUnavailable);
        if (payment.RequiresRefund || payment.RefundedAt.HasValue || string.IsNullOrWhiteSpace(payment.ProviderRef) ||
            payment.CurrencyCode != TableSessionBillingPolicy.Currency)
            return Blocked(OrderRefundCodes.PaymentReview);
        if (snapshot == null) return Blocked(OrderRefundCodes.AllocationUnavailable);
        if (ledger.Any(row => row.SourcePaymentId == payment.Id && OrderRefundPolicy.IsActive(row.State)))
            return Blocked(OrderRefundCodes.PendingRefund);
        if (balance.Available <= 0) return Blocked(OrderRefundCodes.FullyRefunded);
        if (!lines.Any(line => line.AvailableQuantity > 0)) return Blocked(OrderRefundCodes.NoRefundableItems);
        return new(balance, lines, null);
    }
}
