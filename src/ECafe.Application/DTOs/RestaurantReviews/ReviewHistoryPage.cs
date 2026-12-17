namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record ReviewHistoryPage(IReadOnlyList<ReviewModerationHistoryView> Items, string? NextBeforeId);
