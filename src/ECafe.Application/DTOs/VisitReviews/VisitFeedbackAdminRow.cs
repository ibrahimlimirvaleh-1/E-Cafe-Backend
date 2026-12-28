using ECafe.Application.DTOs.RestaurantReviews;

namespace ECafe.Application.DTOs.VisitReviews;

public sealed record VisitFeedbackAdminRow(int TargetId, int RestaurantId, int VisitId, int? ItemId, int Version, bool IsRestricted,
    bool IsDeleted, PublicReview Review, int ReportCount);
