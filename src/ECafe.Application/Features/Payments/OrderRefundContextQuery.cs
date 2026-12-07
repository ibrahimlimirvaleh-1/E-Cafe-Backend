using ECafe.Application.DTOs.Payment;
using MediatR;

namespace ECafe.Application.Features.Payments;

public sealed record OrderRefundContextQuery(
    int RestaurantId,
    int OrderId
) : IRequest<OrderRefundContextResponse>;
