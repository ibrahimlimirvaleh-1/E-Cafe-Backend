namespace ECafe.Application.DTOs.Order;

public sealed record ClosedSaleCorrectionReceipt(int Id, Guid RequestId, int RestaurantId, int TableSessionId,
    int OrderId, int OrderItemId, int SalesWaiterId, int Quantity, int RemainingQuantity,
    decimal SalesAdjustment, decimal CommissionAdjustment, string Kind, string Reason, DateTime RecordedAtUtc);
