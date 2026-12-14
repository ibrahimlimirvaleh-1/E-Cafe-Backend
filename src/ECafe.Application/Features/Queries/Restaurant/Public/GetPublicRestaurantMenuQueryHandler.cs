using ECafe.Application.DTOs.Restaurant.Public;
using ECafe.Application.Services.Restaurant.Abstract;
using MediatR;

namespace ECafe.Application.Features.Queries.Restaurant.Public;

public class GetPublicRestaurantMenuQueryHandler
    : IRequestHandler<GetPublicRestaurantMenuQuery, List<PublicMenuCategoryDto>>
{
    private readonly IRestaurantService _restaurantService;

    public GetPublicRestaurantMenuQueryHandler(IRestaurantService restaurantService)
    {
        _restaurantService = restaurantService;
    }

    public Task<List<PublicMenuCategoryDto>> Handle(
        GetPublicRestaurantMenuQuery request,
        CancellationToken cancellationToken)
        => _restaurantService.GetPublicRestaurantMenuAsync(request.RestaurantId);
}
