using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities;

public sealed class ReviewReport : BaseEntity<int>
{
    public int ReviewId { get; set; }
    public int ReportedByUserId { get; set; }
    public string Reason { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
    public Review Review { get; set; } = null!;
}
