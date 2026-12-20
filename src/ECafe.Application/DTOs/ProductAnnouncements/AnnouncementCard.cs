namespace ECafe.Application.DTOs.ProductAnnouncements;

public sealed record AnnouncementCard(int Id, int Version, string Title, string Body, string Destination, DateTimeOffset PublishedAtUtc,
    int? RestaurantId = null, string? TargetPath = null, string? ButtonLabel = null, string? ImageUrl = null);
