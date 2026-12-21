namespace ECafe.Application.DTOs.Feedback;

public sealed record FeedbackThreadPage(IReadOnlyList<FeedbackThreadSummary> Items, bool HasMore, string? NextCursor);
