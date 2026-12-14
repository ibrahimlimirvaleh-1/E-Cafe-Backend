using ECafe.Application.DTOs.Restaurant.Public;
using MediatR;

namespace ECafe.Application.Features.Queries.Restaurant.Public;

public record GetPublicRestaurantMenuQuery(int RestaurantId) : IRequest<List<PublicMenuCategoryDto>>;
