using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record ReviewEditRequest([property: JsonRequired] Guid RequestId, [property: JsonRequired] int ExpectedVersion, [property: JsonRequired, JsonConverter(typeof(ReviewRatingJsonConverter))] decimal Rating, string? Comment);
