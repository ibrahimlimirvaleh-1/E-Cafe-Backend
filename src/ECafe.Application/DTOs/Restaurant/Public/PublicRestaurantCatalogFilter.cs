namespace ECafe.Application.DTOs.Restaurant.Public;

public sealed record PublicRestaurantCatalogFilter(
    bool OpenNow = false,
    bool DepositFreeOnly = false,
    decimal? MaxDepositAmount = null,
    int? RestaurantGroupId = null,
    decimal? MinimumRating = null);
