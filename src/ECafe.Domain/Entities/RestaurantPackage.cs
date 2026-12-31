using ECafe.Domain.Entities.Base;
using ECafe.Domain.Enums;

namespace ECafe.Domain.Entities;

public sealed class RestaurantPackage : BaseEntity<int>
{
    public string Name { get; set; } = null!;
    public string? InternalDescription { get; set; }
    public bool IsComingSoon { get; set; }
    public bool IsArchived { get; set; }
    public int Revision { get; set; } = 1;
    public int CurrentVersionNumber { get; set; }
    public PackageModule DraftModules { get; set; }

    public decimal? DraftMonthlyPrice { get; set; }
    public List<RestaurantPackageVersion> Versions { get; set; } = [];
}
