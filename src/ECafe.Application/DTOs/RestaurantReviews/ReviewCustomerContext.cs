namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record ReviewCustomerContext(bool CanInteract, int MaxCommentLength, ReviewPage<ReviewVisitView> Visits);
