using ECafe.Application.DTOs.Payment;
using MediatR;

namespace ECafe.Application.Features.Payments;

public sealed record OrderRefundQuoteCommand(
    int RestaurantId,
    int OrderId,
    OrderRefundQuoteRequest Body
) : IRequest<OrderRefundQuoteResponse>;
