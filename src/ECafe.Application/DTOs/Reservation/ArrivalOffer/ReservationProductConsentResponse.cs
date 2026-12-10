namespace ECafe.Application.DTOs.Reservation.ArrivalOffer;

public sealed record ReservationProductConsentResponse(int Id, Guid RequestId, int OfferId, long OfferRevision,
    long SelectionRevision, DateTime AcceptedAt, int ActorUserId, decimal Total,
    IReadOnlyList<ReservationProductConsentLineResponse> Items);
