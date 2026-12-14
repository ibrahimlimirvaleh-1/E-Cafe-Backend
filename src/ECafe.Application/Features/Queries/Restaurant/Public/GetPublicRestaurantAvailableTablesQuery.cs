using ECafe.Application.DTOs.Table;
using MediatR;

namespace ECafe.Application.Features.Queries.Restaurant.Public;

public record GetPublicRestaurantAvailableTablesQuery(int RestaurantId, DateTimeOffset ReservedAt)
    : IRequest<List<TableResponse>>;
