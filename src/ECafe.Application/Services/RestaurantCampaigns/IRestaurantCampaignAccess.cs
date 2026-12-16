namespace ECafe.Application.Services.RestaurantCampaigns;

public interface IRestaurantCampaignAccess
{
    Task<int> RequireManagerAsync(int restaurantId, CancellationToken token);
    Task RequirePublicAsync(int restaurantId, CancellationToken token);
}
