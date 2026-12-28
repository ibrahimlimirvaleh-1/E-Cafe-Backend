namespace ECafe.Application.DTOs.VisitReviews;

public sealed record VisitFeedbackReceipt(Guid RequestId, string Kind, int RestaurantId, int VisitId, int? ItemId, int ReviewId, int TargetId, DateTimeOffset AppliedAt);
