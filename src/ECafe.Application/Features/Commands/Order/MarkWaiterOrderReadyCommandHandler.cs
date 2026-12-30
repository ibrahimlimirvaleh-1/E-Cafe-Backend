using ECafe.Application.DTOs.Order;
using ECafe.Application.Services.Orders.Abstract;
using MediatR;

namespace ECafe.Application.Features.Commands.Order;

public sealed class MarkWaiterOrderReadyCommandHandler(IKitchenOrderService service)
    : IRequestHandler<MarkWaiterOrderReadyCommand, SessionOrderResponse>
{
    /// <summary>Ofisiantın mətbəxsiz hazırlıq əməliyyatını sessiya və sifariş yoxlamasına ötürür.</summary>
    public Task<SessionOrderResponse> Handle(MarkWaiterOrderReadyCommand request, CancellationToken cancellationToken)
        => service.MarkReadyByWaiterAsync(request.RestaurantId, request.TableSessionId, request.OrderId, cancellationToken);
}
