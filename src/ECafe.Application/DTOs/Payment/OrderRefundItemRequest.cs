namespace ECafe.Application.DTOs.Payment;

public sealed record OrderRefundItemRequest(int OrderItemId, int Quantity);
