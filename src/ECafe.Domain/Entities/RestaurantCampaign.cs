using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities;

public sealed class RestaurantCampaign : BaseEntity<int>
{
    public int RestaurantId { get; set; }
    public Restaurant Restaurant { get; set; } = null!;
    public Guid RequestId { get; set; }
    public string CreationFingerprint { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public ICollection<RestaurantCampaignTranslation> Translations { get; set; } = new List<RestaurantCampaignTranslation>();
    public int? ImageFileId { get; set; }
    public File? ImageFile { get; set; }
    public bool IsPublished { get; set; }
    public int Version { get; set; } = 1;
    public int? PublicationVersion { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public DateTime? PublishedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public int? UpdatedByUserId { get; set; }
}
