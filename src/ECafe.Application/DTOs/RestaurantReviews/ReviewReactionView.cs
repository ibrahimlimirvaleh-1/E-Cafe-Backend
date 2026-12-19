namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record ReviewReactionView(int ReviewId, bool Liked, int Version, int LikeCount, bool IsOwn, bool CanLike);
