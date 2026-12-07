using ECafe.Application.DTOs.Payment;
using MediatR;

namespace ECafe.Application.Features.Payments;

public sealed record OrderRefundByRequestQuery(
    int RestaurantId,
    int OrderId,
    Guid RequestId
) : IRequest<OrderRefundOperationResponse>;
