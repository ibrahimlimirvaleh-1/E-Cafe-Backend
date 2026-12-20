namespace ECafe.Application.DTOs.Feedback;

public sealed record FeedbackThreadSummary(int Id, string Destination, int? RestaurantId, string? RestaurantName,
    string Status, int Version, int LastSequence, string Preview, DateTimeOffset UpdatedAtUtc, int UnreadCount);
