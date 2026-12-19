namespace ECafe.Application.DTOs.ProductAnnouncements;

public sealed record AnnouncementWriteRequest(string Destination, IReadOnlyList<int> RoleIds,
    IReadOnlyList<AnnouncementTextRequest> Texts, DateTimeOffset? ExpiresAtUtc, int? ExpectedVersion = null,
    int? RestaurantId = null, string? TargetPath = null);
