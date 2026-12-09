using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.Reservation;

public sealed record ReservationSelectionCreationResponse(int ReservationId, int RestaurantId, long Revision, Guid RequestId);
