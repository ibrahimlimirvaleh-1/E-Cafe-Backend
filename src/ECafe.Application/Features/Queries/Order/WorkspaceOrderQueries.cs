using ECafe.Application.DTOs.Order;
using ECafe.Application.Services.Orders.Abstract;
using ECafe.Shared.DTOs;
using MediatR;

namespace ECafe.Application.Features.Queries.Order;

public sealed record GetWorkspaceOrderRestaurantsQuery(WorkspaceRestaurantRequest Filter)
    : IRequest<PaginatedList<WorkspaceRestaurantOption>>;

public sealed class GetWorkspaceOrderRestaurantsQueryHandler(IWorkspaceOrderService service)
    : IRequestHandler<GetWorkspaceOrderRestaurantsQuery, PaginatedList<WorkspaceRestaurantOption>>
{
    public Task<PaginatedList<WorkspaceRestaurantOption>> Handle(GetWorkspaceOrderRestaurantsQuery request, CancellationToken cancellationToken)
        => service.GetRestaurantsAsync(request.Filter, cancellationToken);
}

public sealed record GetWorkspaceOrdersQuery(int RestaurantId, WorkspaceOrderRequest Filter)
    : IRequest<PaginatedList<WorkspaceOrderListItem>>;
public sealed record GetWorkspaceOrderQuery(int RestaurantId, int OrderId) : IRequest<WorkspaceOrderDetailResponse>;

public sealed class GetWorkspaceOrdersQueryHandler(IWorkspaceOrderService service)
    : IRequestHandler<GetWorkspaceOrdersQuery, PaginatedList<WorkspaceOrderListItem>>
{
    public Task<PaginatedList<WorkspaceOrderListItem>> Handle(GetWorkspaceOrdersQuery request, CancellationToken cancellationToken)
        => service.GetPageAsync(request.RestaurantId, request.Filter, cancellationToken);
}

public sealed class GetWorkspaceOrderQueryHandler(IWorkspaceOrderService service)
    : IRequestHandler<GetWorkspaceOrderQuery, WorkspaceOrderDetailResponse>
{
    public Task<WorkspaceOrderDetailResponse> Handle(GetWorkspaceOrderQuery request, CancellationToken cancellationToken)
        => service.GetByIdAsync(request.RestaurantId, request.OrderId, cancellationToken);
}
