using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record ReviewReportRequest([property: JsonRequired] Guid RequestId, [property: JsonRequired] string Reason);
