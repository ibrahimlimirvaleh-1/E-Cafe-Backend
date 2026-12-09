using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities;

public sealed class ReservationSelectionRevision : BaseEntity<int>
{
    public int ReservationId { get; set; }
    public Reservation Reservation { get; set; } = null!;
    public long Revision { get; set; }
    public Guid RequestId { get; set; }
    public string RequestHash { get; set; } = null!;
    public int ActorUserId { get; set; }
    public DateTime ChangedAt { get; set; }
    public ICollection<ReservationSelectionLine> Lines { get; set; } = new List<ReservationSelectionLine>();
}
