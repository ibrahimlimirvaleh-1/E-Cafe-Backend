namespace ECafe.Application.DTOs.Feedback;

public sealed record FeedbackCreateRequest(Guid RequestId, string Destination, int? RestaurantId, string Body,
    int? ImageFileId = null, string? RecordKind = null, int? RecordId = null);
