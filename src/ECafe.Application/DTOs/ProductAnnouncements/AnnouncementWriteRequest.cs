using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.ProductAnnouncements;

public sealed record AnnouncementWriteRequest(string Destination, IReadOnlyList<int> RoleIds,
    IReadOnlyList<AnnouncementTextRequest> Texts, DateTimeOffset? ExpiresAtUtc, int? ExpectedVersion = null,
    int? RestaurantId = null, string? TargetPath = null)
{
    private int? imageFileId;
    [JsonIgnore] public bool HasImageFileId { get; private set; }
    public int? ImageFileId { get => imageFileId; init { imageFileId = value; HasImageFileId = true; } }
}
