using ECafe.Application.DTOs.Order;
using ECafe.Shared.DTOs;

namespace ECafe.Application.Services.Orders.Abstract;

public interface IWorkspaceOrderService
{
    Task<PaginatedList<WorkspaceRestaurantOption>> GetRestaurantsAsync(WorkspaceRestaurantRequest request,
        CancellationToken cancellationToken);
    Task<PaginatedList<WorkspaceOrderListItem>> GetPageAsync(int restaurantId, WorkspaceOrderRequest request,
        CancellationToken cancellationToken);
    Task<WorkspaceOrderDetailResponse> GetByIdAsync(int restaurantId, int orderId, CancellationToken cancellationToken);
}
