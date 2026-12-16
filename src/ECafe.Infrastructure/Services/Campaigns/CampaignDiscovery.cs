using System.Globalization;
using ECafe.Application.DTOs.RestaurantCampaigns;
using ECafe.Application.Routes;
using ECafe.Application.Services.RestaurantCampaigns;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Services.Campaigns;

public sealed class CampaignDiscovery(ECafeDbContext context) : ICampaignDiscovery
{
    public async Task<IReadOnlyDictionary<int, PublicCampaignSummary>> GetAsync(IReadOnlyCollection<int> restaurantIds, CancellationToken token)
    {
        if (restaurantIds.Count == 0) return new Dictionary<int, PublicCampaignSummary>();
        var languageId = TranslationPolicy.LanguageId(CultureInfo.CurrentUICulture.Name);
        var activeContract = StatusIds.Contract(ContractStatus.Active);
        var visible = context.RestaurantCampaigns.AsNoTracking().Where(row => row.IsPublished &&
            restaurantIds.Contains(row.RestaurantId) && row.Restaurant.IsActive &&
            row.Restaurant.Contracts.Any(contract => contract.StatusId == activeContract));
        var rows = await visible.Where(row => !visible.Any(other => other.RestaurantId == row.RestaurantId &&
                (other.PublishedAt > row.PublishedAt || other.PublishedAt == row.PublishedAt && other.Id > row.Id)))
            .Select(row => new
            {
                row.RestaurantId, row.Id, row.Title, row.Body, row.ImageFileId, row.PublishedAt,
                Count = visible.Count(other => other.RestaurantId == row.RestaurantId),
                Translation = row.Translations.Where(value => value.LanguageId == languageId && value.Language.IsActive)
                    .Select(value => new { value.Title, value.Body }).FirstOrDefault()
            }).ToListAsync(token);
        return rows.ToDictionary(row => row.RestaurantId, row => new PublicCampaignSummary(row.Count,
            new(row.Id, row.RestaurantId, row.Translation?.Title ?? row.Title, row.Translation?.Body ?? row.Body,
                row.ImageFileId.HasValue ? RestaurantCampaignRoutes.ImageUrl(row.RestaurantId, row.Id, true) : null,
                new DateTimeOffset(DateTime.SpecifyKind(row.PublishedAt!.Value, DateTimeKind.Utc)))));
    }
}
