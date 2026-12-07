namespace ECafe.Domain.Policies;

public sealed record RefundableOrderLine(
    PaidOrderLine Paid,
    int RefundedQuantity,
    int ReservedQuantity,
    int AvailableQuantity
);
