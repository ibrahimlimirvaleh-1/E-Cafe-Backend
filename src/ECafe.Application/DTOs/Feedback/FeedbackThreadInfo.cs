namespace ECafe.Application.DTOs.Feedback;

public sealed record FeedbackThreadInfo(int Id, string Destination, int? RestaurantId, string? RestaurantName,
    string Status, int Version, int LastSequence, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc,
    string? RecordKind, int? RecordId, int UnreadCount, FeedbackThreadCapabilities Capabilities);
