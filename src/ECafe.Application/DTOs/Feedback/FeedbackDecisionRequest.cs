namespace ECafe.Application.DTOs.Feedback;

public sealed record FeedbackDecisionRequest(Guid RequestId, int ExpectedVersion, string Reason);
