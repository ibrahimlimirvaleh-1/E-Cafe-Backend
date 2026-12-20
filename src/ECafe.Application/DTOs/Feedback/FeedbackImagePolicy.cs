namespace ECafe.Application.DTOs.Feedback;

public sealed record FeedbackImagePolicy(int FileTypeId, long MaximumBytes,
    IReadOnlyList<string> Extensions, IReadOnlyList<string> ContentTypes);
