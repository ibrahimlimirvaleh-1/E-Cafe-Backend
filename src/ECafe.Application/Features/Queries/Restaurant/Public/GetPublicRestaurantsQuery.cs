using ECafe.Application.DTOs.Restaurant.Public;
using ECafe.Shared.DTOs;
using ECafe.Application.Common.Validation;
using Microsoft.AspNetCore.Mvc;
using MediatR;

namespace ECafe.Application.Features.Queries.Restaurant.Public;

public class GetPublicRestaurantsQuery : IRequest<PaginatedList<PublicRestaurantListItemDto>>
{
    public int PageNumber { get; set; }
    public int PageSize { get; set; }
    public string? Search { get; set; }
    public DateOnly? ReservationDate { get; set; }
    public bool OpenNow { get; set; }
    public bool DepositFreeOnly { get; set; }
    [ModelBinder(BinderType = typeof(CatalogDepositAmountModelBinder))]
    public decimal? MaxDepositAmount { get; set; }
    public int? RestaurantGroupId { get; set; }
    [ModelBinder(BinderType = typeof(CatalogRatingModelBinder))]
    public decimal? MinimumRating { get; set; }
}
