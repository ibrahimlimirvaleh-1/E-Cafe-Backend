using ECafe.Application.DTOs.Restaurant.Public;
using ECafe.Application.Services.Restaurant.Abstract;
using MediatR;

namespace ECafe.Application.Features.Queries.Restaurant.Public;

public class GetPublicRestaurantProfileQueryHandler
    : IRequestHandler<GetPublicRestaurantProfileQuery, PublicRestaurantProfileDto>
{
    private readonly IRestaurantService _restaurantService;

    public GetPublicRestaurantProfileQueryHandler(IRestaurantService restaurantService)
    {
        _restaurantService = restaurantService;
    }

    public Task<PublicRestaurantProfileDto> Handle(
        GetPublicRestaurantProfileQuery request,
        CancellationToken cancellationToken)
        => _restaurantService.GetPublicRestaurantProfileAsync(request.RestaurantId);
}
