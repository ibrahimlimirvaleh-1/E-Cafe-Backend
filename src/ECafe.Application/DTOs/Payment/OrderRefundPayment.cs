namespace ECafe.Application.DTOs.Payment;

public sealed record OrderRefundPayment(
    int Id,
    decimal OriginalAmount,
    decimal CompletedRefundAmount,
    decimal ReservedRefundAmount,
    decimal NetAmount,
    decimal AvailableAmount,
    string CurrencyCode,
    bool IsTest,
    bool CanCreate,
    string? BlockedCode,
    IReadOnlyList<OrderRefundPaidLine> Lines
);
