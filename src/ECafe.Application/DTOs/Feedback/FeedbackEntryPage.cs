namespace ECafe.Application.DTOs.Feedback;

public sealed record FeedbackEntryPage(IReadOnlyList<FeedbackEntryResponse> Items, bool HasMore, int? NextAfterSequence);
