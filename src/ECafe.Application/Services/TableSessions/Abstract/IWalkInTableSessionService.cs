using ECafe.Application.Common.Pagination;
using ECafe.Application.DTOs.TableSession;
using ECafe.Shared.DTOs;

namespace ECafe.Application.Services.TableSessions.Abstract;

public interface IWalkInTableSessionService
{
    Task<PaginatedList<WalkInTableOptionResponse>> GetTablesAsync(int restaurantId, int peopleCount,
        PaginationFilter pagination, CancellationToken cancellationToken = default);
    Task<WaiterTableSessionResponse> OpenAsync(int restaurantId, OpenWalkInTableSessionRequest request,
        CancellationToken cancellationToken = default);
    Task<WaiterTableSessionResponse> CompleteAsync(int restaurantId, int tableSessionId, CancellationToken cancellationToken = default);
}
