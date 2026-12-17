namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record ReviewReplyView(string Body, DateTimeOffset UpdatedAt, bool IsEdited);
