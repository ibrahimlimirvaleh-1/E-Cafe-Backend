namespace ECafe.Application.DTOs.Feedback;

public sealed record FeedbackOperationReceipt(Guid RequestId, string Kind, string Scope, int? ScopeRestaurantId,
    int ThreadId, int EntryId, int Version, DateTimeOffset AppliedAtUtc);
