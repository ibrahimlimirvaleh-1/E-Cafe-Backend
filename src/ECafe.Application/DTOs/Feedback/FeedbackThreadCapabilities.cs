namespace ECafe.Application.DTOs.Feedback;

public sealed record FeedbackThreadCapabilities(bool CanReply, bool CanResolve, bool CanReopen, bool CanMarkRead);
