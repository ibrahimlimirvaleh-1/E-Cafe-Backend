using ECafe.Application.DTOs.Order;
using ECafe.Application.Services.Orders.Abstract;
using MediatR;

namespace ECafe.Application.Features.Commands.Order;

public sealed record CancelWaiterOrderItemsCommand(int RestaurantId, int SessionId, int OrderId, CancelOrderItemsRequest Body) : IRequest<SessionOrderResponse>;
public sealed record CancelCustomerOrderItemsCommand(int SessionId, int OrderId, CancelOrderItemsRequest Body) : IRequest<CustomerSessionOrderResponse>;

public sealed class CancelOrderItemsHandler(IOrderItemCancellationService service) : IRequestHandler<CancelWaiterOrderItemsCommand, SessionOrderResponse>,
    IRequestHandler<CancelCustomerOrderItemsCommand, CustomerSessionOrderResponse>
{
    public Task<SessionOrderResponse> Handle(CancelWaiterOrderItemsCommand request, CancellationToken token)
        => service.CancelForWaiterAsync(request.RestaurantId, request.SessionId, request.OrderId, request.Body, token);
    public Task<CustomerSessionOrderResponse> Handle(CancelCustomerOrderItemsCommand request, CancellationToken token)
        => service.CancelForCustomerAsync(request.SessionId, request.OrderId, request.Body, token);
}
