namespace ECafe.Application.DTOs.Payment;

public sealed record OrderRefundContextResponse(
    int RestaurantId,
    int OrderId,
    int? TableSessionId,
    OrderRefundCapability Capability,
    IReadOnlyList<OrderRefundPayment> Payments,
    IReadOnlyList<OrderRefundOperationResponse> Refunds
);
