using ECafe.Domain.Enums;

namespace ECafe.Application.Services.Payments.Abstract;

public sealed record OrderRefundGatewayResult(
    string SourcePaymentReference,
    string RefundReference,
    decimal Amount,
    string CurrencyCode,
    bool IsTest,
    OrderRefundState State
);
