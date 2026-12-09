using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.Reservation;

public sealed record ReservationSelectionHistoryLine(int ItemId, string Name, decimal InitialUnitPrice, int Quantity, string? Note);
