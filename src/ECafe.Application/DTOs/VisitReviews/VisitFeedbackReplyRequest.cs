using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.VisitReviews;

public sealed record VisitFeedbackReplyRequest([property: JsonRequired] Guid RequestId, [property: JsonRequired] string Body);
