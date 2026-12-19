namespace ECafe.Application.DTOs.ProductAnnouncements;

public sealed record AdminAnnouncementPage(IReadOnlyList<AdminAnnouncement> Items, bool HasMore, int? NextBeforeId);
