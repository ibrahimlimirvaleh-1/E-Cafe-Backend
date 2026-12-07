namespace ECafe.Application.DTOs.Payment;

public sealed record OrderRefundSummary(
    decimal OriginalAmount,
    decimal CompletedRefundAmount,
    decimal ReservedRefundAmount,
    decimal NetAmount,
    decimal AvailableAmount
);
