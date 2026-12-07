namespace ECafe.Application.DTOs.Payment;

public sealed record OrderRefundOperationResponse(
    int Id,
    Guid RequestId,
    int RestaurantId,
    int OrderId,
    int TableSessionId,
    int SourcePaymentId,
    string Status,
    decimal Amount,
    string CurrencyCode,
    bool IsTest,
    string Reason,
    string ManagerNote,
    int ActorUserId,
    DateTime RequestedAt,
    DateTime UpdatedAt,
    DateTime? CompletedAt,
    bool CanRefresh,
    IReadOnlyList<OrderRefundQuoteLine> Items,
    OrderRefundSummary Summary
);
