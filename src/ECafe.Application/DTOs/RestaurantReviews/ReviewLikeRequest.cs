using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record ReviewLikeRequest([property: JsonRequired] Guid RequestId, [property: JsonRequired] int ExpectedVersion, [property: JsonRequired] bool Liked);
