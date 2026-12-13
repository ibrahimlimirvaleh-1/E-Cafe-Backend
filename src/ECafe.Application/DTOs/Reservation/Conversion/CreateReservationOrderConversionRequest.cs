using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.Reservation.Conversion;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateReservationOrderConversionRequest([property: JsonRequired] Guid RequestId,
    [property: JsonRequired] int ExpectedTableSessionId, [property: JsonRequired] long ExpectedSelectionRevision,
    [property: JsonRequired] int OfferId, [property: JsonRequired] long ExpectedOfferRevision,
    [property: JsonRequired] int ConsentId);
