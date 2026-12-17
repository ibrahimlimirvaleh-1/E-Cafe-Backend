namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record ManagerReviewView(PublicReview Review, int ReplyVersion, bool CanReply);
