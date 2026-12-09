using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.Reservation;

public sealed record ReservationSelectionLineResponse(int ItemId, string Name, decimal InitialUnitPrice,
    int Quantity, string? Note, bool Excluded, decimal? LineAmount);
