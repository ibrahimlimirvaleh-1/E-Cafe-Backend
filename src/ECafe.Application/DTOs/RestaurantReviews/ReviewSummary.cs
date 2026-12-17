namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record ReviewSummary(decimal? Average, int Count)
{
    public static ReviewSummary Empty { get; } = new(null, 0);
}
