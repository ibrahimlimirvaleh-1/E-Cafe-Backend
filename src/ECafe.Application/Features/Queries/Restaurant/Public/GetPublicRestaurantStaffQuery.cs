using ECafe.Application.DTOs.Restaurant.Public;
using MediatR;

namespace ECafe.Application.Features.Queries.Restaurant.Public;

public record GetPublicRestaurantStaffQuery(int RestaurantId) : IRequest<List<PublicStaffDto>>;
