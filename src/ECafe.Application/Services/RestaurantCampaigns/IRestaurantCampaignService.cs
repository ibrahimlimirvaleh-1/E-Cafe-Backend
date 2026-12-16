using ECafe.Application.DTOs.File;
using ECafe.Application.DTOs.RestaurantCampaigns;

namespace ECafe.Application.Services.RestaurantCampaigns;

public interface IRestaurantCampaignService
{
    Task<ManagerCampaignPage> PageAsync(int restaurantId, int? beforeId, CancellationToken token);
    Task<ManagerCampaign> GetAsync(int restaurantId, int campaignId, CancellationToken token);
    Task<ManagerCampaign> ByRequestAsync(int restaurantId, Guid requestId, CancellationToken token);
    Task<ManagerCampaign> CreateAsync(int restaurantId, CampaignCreateRequest request, CancellationToken token);
    Task<ManagerCampaign> UpdateAsync(int restaurantId, int campaignId, CampaignUpdateRequest request, CancellationToken token);
    Task<ManagerCampaign> SetPublishedAsync(int restaurantId, int campaignId, CampaignVersionRequest request, bool publish, CancellationToken token);
    Task<PublicCampaignPage> PublicPageAsync(int restaurantId, int? beforeId, CancellationToken token);
    Task<GetFileResponse> ImageAsync(int restaurantId, int campaignId, bool isPublic, CancellationToken token);
}
