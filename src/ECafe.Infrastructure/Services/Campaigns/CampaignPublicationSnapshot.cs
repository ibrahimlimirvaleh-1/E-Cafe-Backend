using ECafe.Application.DTOs.RestaurantCampaigns;
using ECafe.Domain.Policies;

namespace ECafe.Infrastructure.Services.Campaigns;

public sealed record CampaignPublicationSnapshot(string RestaurantName, string Title, string Body, IReadOnlyList<CampaignTranslation> Translations)
{
    /// <summary>Yayım anının dəyişməz mətnindən alıcının dilini seçir; çatışmayan hər sahəni əsas mətnə qaytarır.</summary>
    public (string Title, string Body) Localize(string language)
    {
        var translation = Translations.FirstOrDefault(row => row.LanguageCode == TranslationPolicy.NormalizeLanguage(language));
        return (translation?.Title ?? Title, translation?.Body ?? Body);
    }
}
