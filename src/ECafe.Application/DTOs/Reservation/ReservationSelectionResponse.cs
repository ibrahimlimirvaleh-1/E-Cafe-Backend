using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.Reservation;

public sealed record ReservationSelectionResponse(int ReservationId, int RestaurantId, long Revision,
    bool Active, string Mode, string? ReadOnlyReasonCode, bool StorageSupported, bool CanCreateSelection,
    bool CanConvertToOrder, int MaxNoteLength, IReadOnlyList<ReservationSelectionLineResponse> Items,
    decimal CalculableTotal, DateTime? UpdatedAt);
