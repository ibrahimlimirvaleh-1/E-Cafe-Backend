using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record ReviewModerationRequest([property: JsonRequired] Guid RequestId, [property: JsonRequired] int ExpectedVersion, [property: JsonRequired] bool Restricted, [property: JsonRequired] string Reason);
