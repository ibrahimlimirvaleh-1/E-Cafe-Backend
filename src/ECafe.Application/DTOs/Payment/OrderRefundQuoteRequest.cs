namespace ECafe.Application.DTOs.Payment;

public sealed record OrderRefundQuoteRequest(
    int SourcePaymentId,
    IReadOnlyList<OrderRefundItemRequest> Items
);
