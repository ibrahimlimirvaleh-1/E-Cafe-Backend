namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record ModerationReviewView(int VisitId, int RestaurantId, int Version, bool IsRestricted,
    bool IsDeleted, PublicReview? Review, int ReportCount);
