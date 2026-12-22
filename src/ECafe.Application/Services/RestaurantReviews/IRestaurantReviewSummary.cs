using ECafe.Application.DTOs.RestaurantReviews;

namespace ECafe.Application.Services.RestaurantReviews;

public interface IRestaurantReviewSummary
{
    IQueryable<int> RestaurantIdsAtLeast(IQueryable<int> restaurantIds, decimal minimumRating);
    Task<IReadOnlyDictionary<int, ReviewSummary>> GetAsync(int[] restaurantIds, CancellationToken token);
}
