namespace ECafe.Application.DTOs.Payment;

public sealed record OrderRefundQuoteLine(int OrderItemId, string Name, int Quantity, decimal Amount);
