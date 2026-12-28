using ECafe.Application.DTOs.RestaurantReviews;

namespace ECafe.Application.DTOs.VisitReviews;

public sealed record VisitFeedbackManagementRow(int? ItemId, PublicReview Review, bool CanReply);
