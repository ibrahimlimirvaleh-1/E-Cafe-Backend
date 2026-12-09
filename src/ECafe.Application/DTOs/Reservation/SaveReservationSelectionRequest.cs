using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.Reservation;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveReservationSelectionRequest(
    [property: JsonRequired] Guid RequestId,
    [property: JsonRequired] long ExpectedRevision,
    [property: JsonRequired] IReadOnlyList<ReservationPreselectionItemRequest> Items);
