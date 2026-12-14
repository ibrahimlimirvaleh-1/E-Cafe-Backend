using ECafe.Application.DTOs.Restaurant.Public;
using ECafe.Application.Services.Restaurant.Abstract;
using MediatR;

namespace ECafe.Application.Features.Queries.Restaurant.Public;

public sealed class GetPublicRestaurantGroupsQueryHandler(IRestaurantService restaurants)
    : IRequestHandler<GetPublicRestaurantGroupsQuery, List<PublicRestaurantGroupDto>>
{
    public Task<List<PublicRestaurantGroupDto>> Handle(GetPublicRestaurantGroupsQuery request, CancellationToken cancellationToken)
        => restaurants.GetPublicRestaurantGroupsAsync(cancellationToken);
}
