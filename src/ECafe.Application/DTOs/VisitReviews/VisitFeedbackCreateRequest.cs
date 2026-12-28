using System.Text.Json.Serialization;
using ECafe.Application.DTOs.RestaurantReviews;

namespace ECafe.Application.DTOs.VisitReviews;

public sealed record VisitFeedbackCreateRequest([property: JsonRequired] Guid RequestId, [property: JsonRequired] int ExpectedVersion,
    [property: JsonRequired] int? ItemId, [property: JsonRequired, JsonConverter(typeof(ReviewRatingJsonConverter))] decimal Rating, string? Comment);
