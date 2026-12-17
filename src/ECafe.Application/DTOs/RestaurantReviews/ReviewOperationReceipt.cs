namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record ReviewOperationReceipt(Guid RequestId, string Kind, int RestaurantId, int VisitId, int ReviewId, DateTimeOffset AppliedAt);
