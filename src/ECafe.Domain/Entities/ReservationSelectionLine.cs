using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities;

public sealed class ReservationSelectionLine : BaseEntity<int>
{
    public int RevisionId { get; set; }
    public ReservationSelectionRevision Revision { get; set; } = null!;
    public int ItemId { get; set; }
    public string Name { get; set; } = null!;
    public decimal InitialUnitPrice { get; set; }
    public int Quantity { get; set; }
    public string? Note { get; set; }
}
