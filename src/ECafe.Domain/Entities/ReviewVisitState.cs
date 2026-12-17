using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities;

public sealed class ReviewVisitState : BaseEntity<int>
{
    public int Version { get; set; }
    public bool IsRestricted { get; set; }
    public TableSession Session { get; set; } = null!;
    public ICollection<Review> Reviews { get; set; } = new List<Review>();
}
