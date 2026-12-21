namespace ECafe.Application.DTOs.Feedback;

public sealed record FeedbackMessageRequest(Guid RequestId, int ExpectedVersion, string Body, int? ImageFileId = null);
