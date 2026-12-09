using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.Reservation;

public sealed record ReservationSelectionSaveResponse(Guid RequestId, long AppliedRevision, ReservationSelectionResponse Selection);
