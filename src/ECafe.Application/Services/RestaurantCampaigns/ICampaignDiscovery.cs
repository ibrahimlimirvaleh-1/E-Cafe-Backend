using ECafe.Application.DTOs.RestaurantCampaigns;

namespace ECafe.Application.Services.RestaurantCampaigns;

public interface ICampaignDiscovery
{
    Task<IReadOnlyDictionary<int, PublicCampaignSummary>> GetAsync(IReadOnlyCollection<int> restaurantIds, CancellationToken token);
}
