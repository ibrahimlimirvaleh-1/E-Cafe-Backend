namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record PublicReviewPage(ReviewSummary Summary, IReadOnlyList<PublicReview> Items, int? NextBeforeId);
