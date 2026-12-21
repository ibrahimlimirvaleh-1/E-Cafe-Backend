namespace ECafe.Application.DTOs.Feedback;

public sealed record FeedbackRestaurantPage(IReadOnlyList<FeedbackRestaurant> Items, bool HasMore, int? NextAfterId);
