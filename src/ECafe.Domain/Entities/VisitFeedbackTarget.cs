using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities;

public sealed class VisitFeedbackTarget : BaseEntity<int>
{
    public int VisitId { get; set; }
    public int? ItemId { get; set; }
    public int Version { get; set; }
    public bool IsRestricted { get; set; }
    public TableSession Visit { get; set; } = null!;
    public Item? Item { get; set; }
    public ICollection<VisitFeedback> Reviews { get; set; } = new List<VisitFeedback>();
}
