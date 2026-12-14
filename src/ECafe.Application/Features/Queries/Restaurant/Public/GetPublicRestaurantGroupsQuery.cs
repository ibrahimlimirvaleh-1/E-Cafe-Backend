using ECafe.Application.DTOs.Restaurant.Public;
using MediatR;

namespace ECafe.Application.Features.Queries.Restaurant.Public;

public record GetPublicRestaurantGroupsQuery : IRequest<List<PublicRestaurantGroupDto>>;
