namespace ECafe.Application.DTOs.ProductAnnouncements;

public sealed record AdminAnnouncement(int Id, int Version, string Destination, IReadOnlyList<int> RoleIds,
    IReadOnlyList<AnnouncementTextRequest> Texts, DateTimeOffset CreatedAtUtc, DateTimeOffset? UpdatedAtUtc,
    DateTimeOffset? PublishedAtUtc, DateTimeOffset? ExpiresAtUtc, bool IsPublished, int? RestaurantId = null, string? TargetPath = null,
    int? ImageFileId = null, string? ImageUrl = null);
