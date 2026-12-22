using ECafe.Application.DTOs.RestaurantReviews;
using ECafe.Application.Repository;
using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.RestaurantReviews;

public sealed class RestaurantReviewSummary(IBaseRepository<Review> reviews) : IRestaurantReviewSummary
{
    /// <summary>Uyğun kataloq namizədlərinin görünən rəylərini SQL-də toplayır; yuvarlaqlaşdırılmamış həddi paging və COUNT-dan əvvəl tətbiq edir.</summary>
    public IQueryable<int> RestaurantIdsAtLeast(IQueryable<int> restaurantIds, decimal minimumRating)
        => reviews.Query().Visible().Where(row => restaurantIds.Contains(row.RestaurantId)).GroupBy(row => row.RestaurantId)
            .Where(group => group.Average(row => row.Rating) >= minimumRating).Select(group => group.Key);

    /// <summary>Səhifədən asılı olmayan görünən qiymətləri bir SQL aggregate-də toplayır; ürək və köhnə demo sütunlarını bala qatmır.</summary>
    public async Task<IReadOnlyDictionary<int, ReviewSummary>> GetAsync(int[] restaurantIds, CancellationToken token)
    {
        if (restaurantIds.Length == 0) return new Dictionary<int, ReviewSummary>();
        var rows = await reviews.Query().Visible().Where(row => restaurantIds.Contains(row.RestaurantId))
            .GroupBy(row => row.RestaurantId).Select(group => new { Id = group.Key, Average = group.Average(row => row.Rating), Count = group.Count() })
            .ToListAsync(token);
        return rows.ToDictionary(row => row.Id, row => new ReviewSummary(decimal.Round(row.Average, 1, MidpointRounding.AwayFromZero), row.Count));
    }
}
