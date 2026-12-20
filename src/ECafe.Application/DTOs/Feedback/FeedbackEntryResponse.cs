namespace ECafe.Application.DTOs.Feedback;

public sealed record FeedbackEntryResponse(int Id, int Sequence, string Kind, string AuthorKind, bool IsMine,
    string Body, string? ImageUrl, DateTimeOffset CreatedAtUtc);
