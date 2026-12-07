using ECafe.Application.DTOs.Payment;
using MediatR;

namespace ECafe.Application.Features.Payments;

public sealed record OrderRefundCreateCommand(
    int RestaurantId,
    int OrderId,
    CreateOrderRefundRequest Body
) : IRequest<OrderRefundOperationResponse>;
