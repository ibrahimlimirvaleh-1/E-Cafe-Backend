using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.Reservation.ArrivalOffer;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateReservationProductQuoteRequest([property: JsonRequired] Guid RequestId,
    [property: JsonRequired] long ExpectedSelectionRevision, [property: JsonRequired] long ExpectedOfferRevision,
    [property: JsonRequired] IReadOnlyList<int> ExcludedItemIds);
