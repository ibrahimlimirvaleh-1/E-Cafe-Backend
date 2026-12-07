using ECafe.Application.DTOs.Payment;
using ECafe.Application.Services.Payments;
using ECafe.Domain.Entities;
using ECafe.Domain.Policies;

namespace ECafe.Application.Mappings;

public static class OrderRefundMapper
{
    /// <summary>Əvvəlcədən qiymətləndirilmiş ödənişi API görünüşünə çevirir; refund icazəsini və maliyyə limitini özü müəyyən etmir.</summary>
    public static OrderRefundPayment MapPayment(Payment payment, OrderRefundPaymentAssessment assessment)
        => new(payment.Id, payment.Amount, assessment.Balance.Completed, assessment.Balance.Reserved,
            assessment.Balance.Net, assessment.Balance.Available, payment.CurrencyCode, payment.IsTest,
            assessment.CanCreate, assessment.BlockedCode,
            assessment.Lines.Select(line => new OrderRefundPaidLine(line.Paid.OrderItemId, line.Paid.Name, line.Paid.Quantity,
                line.RefundedQuantity, line.ReservedQuantity, line.AvailableQuantity, line.Paid.UnitAmount, line.Paid.Amount)).ToList());

    /// <summary>Davamlı refund qeydini hesablanmış balansla API cavabına çevirir; entity və ilkin ödənişi dəyişmir.</summary>
    public static OrderRefundOperationResponse MapOperation(Payment payment, OrderRefund row,
        OrderRefundBalance balance, bool canRefresh)
        => new(row.Id, row.RequestId, row.RestaurantId, row.OrderId, row.TableSessionId, row.SourcePaymentId,
            row.State.ToString().ToLowerInvariant(), row.Amount, row.CurrencyCode, row.IsTest, row.Reason, row.ManagerNote,
            row.ActorUserId, row.RequestedAt, row.LastCheckedAt, row.CompletedAt, canRefresh,
            row.Lines.OrderBy(line => line.OrderItemId).Select(line => new OrderRefundQuoteLine(line.OrderItemId, line.NameSnapshot, line.Quantity, line.Amount)).ToList(),
            new(payment.Amount, balance.Completed, balance.Reserved, balance.Net, balance.Available));
}
