using ECafe.Application.DTOs.Order;
using MediatR;

namespace ECafe.Application.Features.Commands.Order;

public sealed record MarkWaiterOrderReadyCommand(int RestaurantId, int TableSessionId, int OrderId)
    : IRequest<SessionOrderResponse>;
