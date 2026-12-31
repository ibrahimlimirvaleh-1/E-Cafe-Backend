using ECafe.Domain.Entities.Base;
using ECafe.Domain.Enums;

namespace ECafe.Domain.Entities;

public sealed class RestaurantPackageVersion : BaseEntity<int>
{
    public int PackageId { get; set; }
    public int Version { get; set; }
    public PackageModule Modules { get; set; }

    public decimal? MonthlyPrice { get; set; }
    public DateTime PublishedAt { get; set; }
    public RestaurantPackage Package { get; set; } = null!;
}
