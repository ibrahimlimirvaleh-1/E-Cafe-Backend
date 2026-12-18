namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record OwnReview(int Id, decimal Rating, string? Comment, DateTimeOffset CreatedAt,
    DateTimeOffset? EditedAt, string Visibility);
