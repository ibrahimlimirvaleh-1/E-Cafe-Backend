using ECafe.Application.DTOs.Feedback;
using ECafe.Application.DTOs.File;

namespace ECafe.Application.Services.Feedback;

public interface ICustomerFeedbackService
{
    Task<FeedbackCapabilities> CapabilitiesAsync(FeedbackScope scope, CancellationToken token);
    Task<FeedbackThreadPage> ListAsync(FeedbackScope scope, string? status, bool unreadOnly, string? cursor, CancellationToken token);
    Task<FeedbackThreadInfo> GetAsync(FeedbackScope scope, int id, CancellationToken token);
    Task<FeedbackEntryPage> EntriesAsync(FeedbackScope scope, int id, int afterSequence, CancellationToken token);
    Task<FeedbackOperationReceipt> CreateAsync(FeedbackCreateRequest request, CancellationToken token);
    Task<FeedbackOperationReceipt> MessageAsync(FeedbackScope scope, int id, FeedbackMessageRequest request, CancellationToken token);
    Task<FeedbackOperationReceipt> ResolveAsync(FeedbackScope scope, int id, FeedbackDecisionRequest request, CancellationToken token);
    Task<FeedbackOperationReceipt> ReopenAsync(int id, FeedbackDecisionRequest request, CancellationToken token);
    Task<FeedbackOperationReceipt> ByRequestAsync(FeedbackScope scope, Guid requestId, CancellationToken token);
    Task MarkReadAsync(FeedbackScope scope, int id, FeedbackReadRequest request, CancellationToken token);
    Task<GetFileResponse> ImageAsync(FeedbackScope scope, int id, int entryId, CancellationToken token);
    Task<FeedbackRestaurantPage> RestaurantsAsync(string? search, int? afterId, CancellationToken token);
    Task<FeedbackRecordPage> RecordsAsync(string kind, int? restaurantId, int? beforeId, CancellationToken token);
}
