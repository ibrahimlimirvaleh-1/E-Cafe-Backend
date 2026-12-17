using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record ReviewWriteRequest([property: JsonRequired] Guid RequestId, [property: JsonRequired] int VisitId, [property: JsonRequired] int ExpectedVersion, [property: JsonRequired, JsonConverter(typeof(ReviewRatingJsonConverter))] decimal Rating, string? Comment);
