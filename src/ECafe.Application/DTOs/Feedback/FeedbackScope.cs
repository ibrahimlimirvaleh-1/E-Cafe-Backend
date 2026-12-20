namespace ECafe.Application.DTOs.Feedback;

public sealed record FeedbackScope(string Audience, int? RestaurantId = null);
