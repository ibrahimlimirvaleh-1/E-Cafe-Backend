namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record ReviewReportView(int Id, int ReviewId, int ReportedByUserId, string Reason, DateTimeOffset CreatedAt);
