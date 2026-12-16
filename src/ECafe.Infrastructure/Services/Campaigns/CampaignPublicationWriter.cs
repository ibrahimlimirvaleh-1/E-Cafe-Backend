using System.Text.Json;
using ECafe.Application.DTOs.RestaurantCampaigns;
using ECafe.Application.Services.RestaurantCampaigns;
using ECafe.Domain.Entities;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Services.Campaigns;

public sealed class CampaignPublicationWriter(ECafeDbContext context) : ICampaignPublicationWriter
{
    public async Task EnqueueAsync(RestaurantCampaign campaign, CancellationToken token)
    {
        if (!campaign.IsPublished || campaign.PublishedAt is null || campaign.PublicationVersion != campaign.Version)
            throw new InvalidOperationException("A publication requires the current publish transition.");
        if (context.Database.IsRelational() && context.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Publication and campaign must share a transaction.");
        var restaurantName = await context.Restaurants.Where(row => row.Id == campaign.RestaurantId).Select(row => row.Name).SingleAsync(token);
        var languages = await context.Languages.Where(row => row.IsActive).Select(row => row.Id).ToArrayAsync(token);
        var translations = campaign.Translations.Where(row => row.LanguageId != TranslationPolicy.DefaultLanguageId && languages.Contains(row.LanguageId))
            .Select(row => new CampaignTranslation(TranslationPolicy.Code((ECafe.Domain.Enums.LanguageCode)row.LanguageId), row.Title, row.Body)).ToArray();
        var snapshot = new CampaignPublicationSnapshot(restaurantName, campaign.Title, campaign.Body, translations);
        context.CampaignPublications.Add(new CampaignPublication
        {
            CampaignId = campaign.Id, CampaignVersion = campaign.Version, PublishedAt = campaign.PublishedAt.Value,
            SnapshotJson = JsonSerializer.Serialize(snapshot),
            AudienceMaxUserId = await context.Users.Select(row => (int?)row.Id).MaxAsync(token) ?? 0
        });
    }
}
