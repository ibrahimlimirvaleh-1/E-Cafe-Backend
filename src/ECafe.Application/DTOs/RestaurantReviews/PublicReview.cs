namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record PublicReview(int Id, string AuthorName, decimal Rating, string? Comment,
    DateTimeOffset CreatedAt, DateTimeOffset? EditedAt, int LikeCount, ReviewReplyView? Reply);
