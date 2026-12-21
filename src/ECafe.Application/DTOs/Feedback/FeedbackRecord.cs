namespace ECafe.Application.DTOs.Feedback;

public sealed record FeedbackRecord(string Kind, int Id, int RestaurantId, DateTimeOffset CreatedAtUtc);
