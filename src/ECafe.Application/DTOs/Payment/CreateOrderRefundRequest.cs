namespace ECafe.Application.DTOs.Payment;

public sealed record CreateOrderRefundRequest(
    Guid RequestId,
    int SourcePaymentId,
    IReadOnlyList<OrderRefundItemRequest> Items,
    string Reason,
    string ManagerNote,
    decimal ExpectedAmount,
    string QuoteFingerprint
);
