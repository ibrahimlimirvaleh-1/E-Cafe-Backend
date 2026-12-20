namespace ECafe.Application.DTOs.ProductAnnouncements;

public sealed record AnnouncementImagePolicy(int FileTypeId, long MaximumBytes, IReadOnlyList<string> Extensions, IReadOnlyList<string> ContentTypes);
