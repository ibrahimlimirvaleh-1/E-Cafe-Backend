using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities;

public sealed class ReservationProductOffer : BaseEntity<int>
{
    public int ReservationId { get; set; }
    public Reservation Reservation { get; set; } = null!;
    public int SelectionRevisionId { get; set; }
    public ReservationSelectionRevision Selection { get; set; } = null!;
    public long SelectionRevision { get; set; }
    public long Revision { get; set; }
    public Guid RequestId { get; set; }
    public string RequestHash { get; set; } = null!;
    public string TermsHash { get; set; } = null!;
    public int ActorUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public decimal Total { get; set; }
    public decimal InitialIncludedTotal { get; set; }
    public ICollection<ReservationProductOfferLine> Lines { get; set; } = new List<ReservationProductOfferLine>();
}
