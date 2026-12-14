using ECafe.Application.DTOs.Restaurant.Public;
using ECafe.Application.Services.Restaurant.Abstract;
using MediatR;

namespace ECafe.Application.Features.Queries.Restaurant.Public;

public class GetPublicRestaurantTablesQueryHandler
    : IRequestHandler<GetPublicRestaurantTablesQuery, List<PublicTableDto>>
{
    private readonly IRestaurantService _restaurantService;

    public GetPublicRestaurantTablesQueryHandler(IRestaurantService restaurantService)
    {
        _restaurantService = restaurantService;
    }

    public Task<List<PublicTableDto>> Handle(
        GetPublicRestaurantTablesQuery request,
        CancellationToken cancellationToken)
        => _restaurantService.GetPublicRestaurantTablesAsync(request.RestaurantId);
}
