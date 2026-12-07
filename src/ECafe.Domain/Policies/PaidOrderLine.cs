namespace ECafe.Domain.Policies;

public sealed record PaidOrderLine(
    int OrderId,
    int OrderItemId,
    string Name,
    int Quantity,
    decimal UnitAmount,
    decimal Amount
);
