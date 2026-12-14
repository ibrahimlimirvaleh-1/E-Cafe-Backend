using ECafe.Application.DTOs.Table;
using ECafe.Application.Services.Table.Abstract;
using MediatR;

namespace ECafe.Application.Features.Queries.Restaurant.Public;

public class GetPublicRestaurantAvailableTablesQueryHandler
    : IRequestHandler<GetPublicRestaurantAvailableTablesQuery, List<TableResponse>>
{
    private readonly ITableService _tableService;

    public GetPublicRestaurantAvailableTablesQueryHandler(ITableService tableService)
    {
        _tableService = tableService;
    }

    public Task<List<TableResponse>> Handle(
        GetPublicRestaurantAvailableTablesQuery request,
        CancellationToken cancellationToken)
        => _tableService.GetAvailableForReservationAsync(request.RestaurantId, request.ReservedAt);
}
