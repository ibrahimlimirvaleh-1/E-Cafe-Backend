namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record ReviewModerationHistoryView(string Id, bool IsRestricted, string Reason, DateTimeOffset At, int ActorUserId);
