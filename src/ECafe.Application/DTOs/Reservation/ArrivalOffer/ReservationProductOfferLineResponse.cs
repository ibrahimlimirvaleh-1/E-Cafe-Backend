namespace ECafe.Application.DTOs.Reservation.ArrivalOffer;

public sealed record ReservationProductOfferLineResponse(int ItemId, string Name, string? CurrentName, int Quantity,
    string? Note, decimal InitialUnitPrice, decimal? CurrentUnitPrice, string Availability,
    bool ExcludedByCustomer, bool Included, decimal? LineAmount);
