using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities;

public sealed class SiteHolidaySetting : BaseEntity<int>
{
    public bool Enabled { get; set; }
    public string? PresetKey { get; set; }
    public int Revision { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
}
