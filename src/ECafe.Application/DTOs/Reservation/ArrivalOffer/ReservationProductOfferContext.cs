namespace ECafe.Application.DTOs.Reservation.ArrivalOffer;

public sealed record ReservationProductOfferContext(int ReservationId, int RestaurantId, long SelectionRevision,
    bool ArrivalConfirmed, bool Available, bool CanRequestQuote, bool CanConsent, bool CanConvertToOrder,
    string? UnavailableReasonCode, ReservationProductOfferResponse? Offer,
    ReservationProductConsentResponse? Consent, bool ConsentCurrent);
