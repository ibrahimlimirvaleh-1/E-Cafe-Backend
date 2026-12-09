using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.Reservation;

public sealed record ReservationSelectionHistoryResponse(long Revision, Guid RequestId, DateTime ChangedAt,
    IReadOnlyList<ReservationSelectionHistoryLine> Items);
