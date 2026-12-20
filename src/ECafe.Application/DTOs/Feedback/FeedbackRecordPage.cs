namespace ECafe.Application.DTOs.Feedback;

public sealed record FeedbackRecordPage(IReadOnlyList<FeedbackRecord> Items, bool HasMore, int? NextBeforeId);
