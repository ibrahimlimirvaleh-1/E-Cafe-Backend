using ECafe.Application.DTOs.Order;
using ECafe.Shared.DTOs;
using ECafe.Application.DTOs.Lookup;

namespace ECafe.Application.Services.Orders.Abstract;

public interface IWorkspaceOrderService
{
    Task<IReadOnlyList<LookupItemResponse>> GetSourcesAsync(int restaurantId, CancellationToken cancellationToken);
    Task<PaginatedList<WorkspaceRestaurantOption>> GetRestaurantsAsync(WorkspaceRestaurantRequest request,
        CancellationToken cancellationToken);
    Task<PaginatedList<WorkspaceOrderListItem>> GetPageAsync(int restaurantId, WorkspaceOrderRequest request,
        CancellationToken cancellationToken);
    Task<WorkspaceOrderDetailResponse> GetByIdAsync(int restaurantId, int orderId, CancellationToken cancellationToken);
}
