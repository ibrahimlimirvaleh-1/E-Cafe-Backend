namespace ECafe.Application.DTOs.Reservation.ArrivalOffer;

public sealed record ReservationProductConsentLineResponse(int ItemId, string Name, int Quantity, string? Note,
    decimal UnitPrice, decimal LineAmount);
