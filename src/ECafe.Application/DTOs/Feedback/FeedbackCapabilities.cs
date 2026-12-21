namespace ECafe.Application.DTOs.Feedback;

public sealed record FeedbackCapabilities(string Audience, int? RestaurantId, bool CanCreate, bool CanRead,
    int MaximumRequestBytes, int PageSize, FeedbackImagePolicy? Image);
