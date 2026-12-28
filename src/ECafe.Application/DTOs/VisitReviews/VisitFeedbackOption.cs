using ECafe.Application.DTOs.RestaurantReviews;

namespace ECafe.Application.DTOs.VisitReviews;

public sealed record VisitFeedbackOption(int? ItemId, string? ItemName, int Version, bool CanCreate, bool AwaitingAdminReview, OwnReview? Review);
