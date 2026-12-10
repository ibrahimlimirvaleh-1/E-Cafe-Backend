using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.Reservation.ArrivalOffer;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AcceptReservationProductOfferRequest([property: JsonRequired] Guid RequestId,
    [property: JsonRequired] int OfferId, [property: JsonRequired] long ExpectedOfferRevision,
    [property: JsonRequired] bool Accepted);
