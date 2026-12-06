using ECafe.Application.DTOs.Order;
using ECafe.Domain.Enums;
using ECafe.Shared.DTOs;

namespace ECafe.Application.Repositories.Order;

public sealed record WorkspaceOrderScope(int UserId, RoleCode Role, int RestaurantId);
public sealed record WorkspaceOrderFilter(DateTime StartUtc, DateTime EndUtc, int PageNumber, int PageSize,
    int? StatusId, int? SourceId, int? TableId, string? Search, string? StatusGroup = null);

public interface IWorkspaceOrderRepository
{
    Task<string?> GetTimeZoneAsync(WorkspaceOrderScope scope, CancellationToken token);
    Task<PaginatedList<WorkspaceRestaurantOption>> GetRestaurantsAsync(WorkspaceOrderScope scope,
        WorkspaceRestaurantRequest request, CancellationToken token);
    Task<PaginatedList<WorkspaceOrderListItem>> GetPageAsync(WorkspaceOrderScope scope, WorkspaceOrderFilter filter,
        CancellationToken token);
    Task<Domain.Entities.Order?> GetByIdAsync(WorkspaceOrderScope scope, int orderId, CancellationToken token);
}
