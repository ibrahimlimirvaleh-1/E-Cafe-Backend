namespace ECafe.Application.DTOs.Payment;

public sealed record OrderRefundQuoteResponse(
    int SourcePaymentId,
    int OrderId,
    decimal Amount,
    string CurrencyCode,
    bool IsTest,
    string QuoteFingerprint,
    IReadOnlyList<OrderRefundQuoteLine> Items
);
