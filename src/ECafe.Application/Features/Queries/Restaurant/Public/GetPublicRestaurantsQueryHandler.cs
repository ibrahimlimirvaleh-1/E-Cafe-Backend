using ECafe.Application.DTOs.Restaurant.Public;
using ECafe.Application.Services.Restaurant.Abstract;
using ECafe.Shared.DTOs;
using MediatR;

namespace ECafe.Application.Features.Queries.Restaurant.Public;

public class GetPublicRestaurantsQueryHandler
    : IRequestHandler<GetPublicRestaurantsQuery, PaginatedList<PublicRestaurantListItemDto>>
{
    private readonly IRestaurantService _restaurantService;

    public GetPublicRestaurantsQueryHandler(IRestaurantService restaurantService)
    {
        _restaurantService = restaurantService;
    }

    public Task<PaginatedList<PublicRestaurantListItemDto>> Handle(
        GetPublicRestaurantsQuery request,
        CancellationToken cancellationToken)
    {
        var filter = new PaginationFilter(request.PageNumber, request.PageSize);
        return _restaurantService.GetPublicRestaurantsAsync(filter, request.Search, request.ReservationDate,
            new(request.OpenNow, request.DepositFreeOnly, request.MaxDepositAmount, request.RestaurantGroupId, request.MinimumRating), cancellationToken);
    }
}
