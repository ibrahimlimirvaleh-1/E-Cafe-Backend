using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.Reservation;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReservationPreselectionItemRequest(int ItemId, int Quantity, string? Note = null);
