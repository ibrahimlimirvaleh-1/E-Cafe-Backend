namespace ECafe.Application.DTOs.ProductAnnouncements;

public sealed record AnnouncementRestaurantPage(IReadOnlyList<AnnouncementRestaurantOption> Items, bool HasMore, int? NextAfterId);
