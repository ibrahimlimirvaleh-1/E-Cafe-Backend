using ECafe.Application.DTOs.RestaurantReviews;

namespace ECafe.Application.DTOs.VisitReviews;

public sealed record VisitFeedbackCustomerContext(int VisitId, string EligibilityCode, VisitFeedbackOption Service, ReviewPage<VisitFeedbackOption> Foods);
