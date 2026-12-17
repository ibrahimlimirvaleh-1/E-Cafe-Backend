namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record ReviewVisitView(int VisitId, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt,
    string EligibilityCode, bool CanCreate, int Version, bool AwaitingAdminReview, OwnReview? Review);
