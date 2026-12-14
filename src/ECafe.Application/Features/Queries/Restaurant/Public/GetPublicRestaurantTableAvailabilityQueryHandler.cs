using ECafe.Application.DTOs.Table;
using ECafe.Application.Services.Table.Abstract;
using MediatR;

namespace ECafe.Application.Features.Queries.Restaurant.Public;

public class GetPublicRestaurantTableAvailabilityQueryHandler
    : IRequestHandler<GetPublicRestaurantTableAvailabilityQuery, TableAvailabilityResponse>
{
    private readonly ITableService _tableService;

    public GetPublicRestaurantTableAvailabilityQueryHandler(ITableService tableService)
    {
        _tableService = tableService;
    }

    public Task<TableAvailabilityResponse> Handle(
        GetPublicRestaurantTableAvailabilityQuery request,
        CancellationToken cancellationToken)
        => _tableService.CheckAvailabilityAsync(request.RestaurantId, request.ReservedAt);
}
