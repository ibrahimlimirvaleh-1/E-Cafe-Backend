using ECafe.Application.DTOs.TableSession;
using ECafe.Application.Services.TableSessions.Abstract;
using ECafe.Shared.DTOs;
using MediatR;

namespace ECafe.Application.Features.Queries.TableSession;

public sealed record GetWalkInTablesQuery(int RestaurantId, int PeopleCount, PaginationFilter Pagination)
    : IRequest<PaginatedList<WalkInTableOptionResponse>>;
public sealed class GetWalkInTablesQueryHandler(IWalkInTableSessionService service)
    : IRequestHandler<GetWalkInTablesQuery, PaginatedList<WalkInTableOptionResponse>>
{
    public Task<PaginatedList<WalkInTableOptionResponse>> Handle(GetWalkInTablesQuery request, CancellationToken cancellationToken)
        => service.GetTablesAsync(request.RestaurantId, request.PeopleCount, request.Pagination, cancellationToken);
}
