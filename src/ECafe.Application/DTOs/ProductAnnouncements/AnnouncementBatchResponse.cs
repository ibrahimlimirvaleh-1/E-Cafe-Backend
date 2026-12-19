namespace ECafe.Application.DTOs.ProductAnnouncements;

public sealed record AnnouncementBatchResponse(int RoleId, int? RestaurantId, IReadOnlyList<AnnouncementCard> Items, bool HasMore);
