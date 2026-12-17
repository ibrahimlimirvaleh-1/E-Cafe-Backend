using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record ReviewReplyRequest([property: JsonRequired] Guid RequestId, [property: JsonRequired] int ExpectedVersion, [property: JsonRequired] string Body);
