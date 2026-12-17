using ECafe.Application.DTOs.RestaurantReviews;

namespace ECafe.Application.Services.RestaurantReviews;

public interface IRestaurantReviewSummary
{
    Task<IReadOnlyDictionary<int, ReviewSummary>> GetAsync(int[] restaurantIds, CancellationToken token);
}
