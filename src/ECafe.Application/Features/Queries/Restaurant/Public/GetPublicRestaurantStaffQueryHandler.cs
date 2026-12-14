using ECafe.Application.DTOs.Restaurant.Public;
using ECafe.Application.Services.Restaurant.Abstract;
using MediatR;

namespace ECafe.Application.Features.Queries.Restaurant.Public;

public class GetPublicRestaurantStaffQueryHandler
    : IRequestHandler<GetPublicRestaurantStaffQuery, List<PublicStaffDto>>
{
    private readonly IRestaurantService _restaurantService;

    public GetPublicRestaurantStaffQueryHandler(IRestaurantService restaurantService)
    {
        _restaurantService = restaurantService;
    }

    public Task<List<PublicStaffDto>> Handle(
        GetPublicRestaurantStaffQuery request,
        CancellationToken cancellationToken)
        => _restaurantService.GetPublicRestaurantStaffAsync(request.RestaurantId);
}
