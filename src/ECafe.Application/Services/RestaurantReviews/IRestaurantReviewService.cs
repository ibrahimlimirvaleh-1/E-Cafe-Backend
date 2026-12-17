using ECafe.Application.DTOs.RestaurantReviews;

namespace ECafe.Application.Services.RestaurantReviews;

public interface IRestaurantReviewService
{
    Task<PublicReviewPage> PublicPageAsync(int restaurantId, int? beforeId, CancellationToken token);
    Task<ReviewCustomerContext> CustomerAsync(int restaurantId, int? beforeVisitId, CancellationToken token);
    Task<IReadOnlyList<ReviewReactionView>> ReactionsAsync(int restaurantId, int[] reviewIds, CancellationToken token);
    Task<ReviewPage<ManagerReviewView>> ManagerAsync(int restaurantId, int? beforeId, CancellationToken token);
    Task<ReviewPage<ModerationReviewView>> AdminAsync(int? restaurantId, int? beforeVisitId, CancellationToken token);
    Task<ReviewPage<ReviewReportView>> ReportsAsync(int visitId, int? beforeId, CancellationToken token);
    Task<ReviewHistoryPage> HistoryAsync(int visitId, long? beforeId, CancellationToken token);
    Task<ReviewOperationReceipt> ByRequestAsync(int restaurantId, Guid requestId, string audience, CancellationToken token);
    Task<ReviewOperationReceipt> CreateAsync(int restaurantId, ReviewWriteRequest request, CancellationToken token);
    Task<ReviewOperationReceipt> EditAsync(int restaurantId, int reviewId, ReviewEditRequest request, CancellationToken token);
    Task<ReviewOperationReceipt> DeleteAsync(int restaurantId, int reviewId, ReviewVersionRequest request, CancellationToken token);
    Task<ReviewOperationReceipt> LikeAsync(int restaurantId, int reviewId, ReviewLikeRequest request, CancellationToken token);
    Task<ReviewOperationReceipt> ReplyAsync(int restaurantId, int reviewId, ReviewReplyRequest request, CancellationToken token);
    Task<ReviewOperationReceipt> DeleteReplyAsync(int restaurantId, int reviewId, ReviewVersionRequest request, CancellationToken token);
    Task<ReviewOperationReceipt> ReportAsync(int restaurantId, int reviewId, ReviewReportRequest request, CancellationToken token);
    Task<ReviewOperationReceipt> ModerateAsync(int restaurantId, int visitId, ReviewModerationRequest request, CancellationToken token);
}
