using ECafe.Application.DTOs.Restaurant.Public;
using MediatR;

namespace ECafe.Application.Features.Queries.Restaurant.Public;

public record GetPublicRestaurantProfileQuery(int RestaurantId) : IRequest<PublicRestaurantProfileDto>;
