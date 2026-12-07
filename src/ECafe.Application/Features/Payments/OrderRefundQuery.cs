using ECafe.Application.DTOs.Payment;
using MediatR;

namespace ECafe.Application.Features.Payments;

public sealed record OrderRefundQuery(
    int RestaurantId,
    int OrderId,
    int RefundId
) : IRequest<OrderRefundOperationResponse>;
