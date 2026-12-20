using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities;

public sealed class ProductAnnouncement : AuditableSoftDeletableEntity<int>
{
    public int Version { get; set; } = 1;
    public string Destination { get; set; } = string.Empty;
    public int? RestaurantId { get; set; }
    public Restaurant? Restaurant { get; set; }
    public string? TargetPath { get; set; }
    public int? ImageFileId { get; set; }
    public File? ImageFile { get; set; }
    public DateTime? PublishedAtUtc { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
    public ICollection<ProductAnnouncementText> Texts { get; set; } = [];
    public ICollection<ProductAnnouncementRole> Roles { get; set; } = [];
}
