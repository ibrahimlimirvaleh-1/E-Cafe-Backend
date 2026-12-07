namespace ECafe.Application.DTOs.Payment;

public sealed record OrderRefundPaidLine(
    int OrderItemId,
    string Name,
    int PaidQuantity,
    int RefundedQuantity,
    int ReservedQuantity,
    int RefundableQuantity,
    decimal PaidUnitAmount,
    decimal PaidLineAmount
);
