using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record ReviewVersionRequest([property: JsonRequired] Guid RequestId, [property: JsonRequired] int ExpectedVersion);
