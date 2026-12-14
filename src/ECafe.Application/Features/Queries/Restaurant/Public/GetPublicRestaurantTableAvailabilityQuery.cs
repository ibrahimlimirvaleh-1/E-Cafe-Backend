using ECafe.Application.DTOs.Table;
using MediatR;

namespace ECafe.Application.Features.Queries.Restaurant.Public;

public record GetPublicRestaurantTableAvailabilityQuery(int RestaurantId, DateTimeOffset ReservedAt)
    : IRequest<TableAvailabilityResponse>;
