using ECafe.Application.DTOs.Payment;
using MediatR;

namespace ECafe.Application.Features.Payments;

public sealed record OrderRefundRefreshCommand(
    int RestaurantId,
    int OrderId,
    int RefundId
) : IRequest<OrderRefundOperationResponse>;
