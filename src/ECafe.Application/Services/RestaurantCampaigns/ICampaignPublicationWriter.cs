using ECafe.Domain.Entities;

namespace ECafe.Application.Services.RestaurantCampaigns;

public interface ICampaignPublicationWriter
{
    Task EnqueueAsync(RestaurantCampaign campaign, CancellationToken token);
}
