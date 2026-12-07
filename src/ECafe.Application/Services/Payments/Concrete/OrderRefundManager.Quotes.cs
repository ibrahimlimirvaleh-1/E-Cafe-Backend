using ECafe.Application.DTOs.Payment;
using ECafe.Application.Common.Exceptions;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;

namespace ECafe.Application.Services.Payments.Concrete;

public sealed partial class OrderRefundManager
{
    /// <summary>Say, pul ve revisionu server snapshotundan hesablayir; basqa sifarisin setri ve aktiv refund eyni kilidde yeniden redd edilir.</summary>
    private OrderRefundQuoteResponse BuildQuote(OrderRefundScope scope, OrderRefundQuoteRequest request, IReadOnlyList<OrderRefund> ledger)
    {
        OrderRefundRequestPolicy.ValidateItems(request.Items);
        var payment = SourcePayments(scope).SingleOrDefault(payment => payment.Id == request.SourcePaymentId)
            ?? throw new NotFoundException(ErrorCode.PaymentNotFound);
        var assessment = AssessPayment(scope.Order.Id, payment, ledger);
        if (!assessment.CanCreate)
            throw new BusinessRuleException(assessment.BlockedCode == OrderRefundCodes.PendingRefund ? ErrorCode.OrderRefundPending : ErrorCode.OrderRefundUnavailable);
        var selected = new List<OrderRefundQuoteLine>();
        foreach (var item in request.Items.OrderBy(item => item.OrderItemId))
        {
            var line = assessment.Lines.SingleOrDefault(line => line.Paid.OrderItemId == item.OrderItemId);
            if (line == null || !scope.Order.OrderItems.Any(actual => actual.Id == item.OrderItemId && !actual.IsDeleted))
                throw new BadRequestException(ErrorCode.OrderRefundRequestInvalid);
            if (item.Quantity > line.AvailableQuantity || line.Paid.UnitAmount <= 0)
                throw new BusinessRuleException(ErrorCode.OrderRefundLimitExceeded);
            selected.Add(new(item.OrderItemId, line.Paid.Name, item.Quantity, item.Quantity * line.Paid.UnitAmount));
        }
        var amount = selected.Sum(line => line.Amount);
        if (amount <= 0 || amount > assessment.Balance.Available) throw new BusinessRuleException(ErrorCode.OrderRefundLimitExceeded);
        var fingerprint = OrderRefundFingerprint.ForQuote(scope.Access.RestaurantId, scope.Order.Id, payment, ledger, selected);
        return new(payment.Id, scope.Order.Id, amount, payment.CurrencyCode, payment.IsTest, fingerprint, selected);
    }

}
