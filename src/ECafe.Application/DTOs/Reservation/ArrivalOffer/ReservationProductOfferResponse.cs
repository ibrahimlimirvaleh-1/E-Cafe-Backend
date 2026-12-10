namespace ECafe.Application.DTOs.Reservation.ArrivalOffer;

public sealed record ReservationProductOfferResponse(int Id, long Revision, long SelectionRevision, DateTime CreatedAt,
    bool TermsCurrent, IReadOnlyList<ReservationProductOfferLineResponse> Items, decimal Total,
    decimal InitialIncludedTotal, decimal PriceDifference);
