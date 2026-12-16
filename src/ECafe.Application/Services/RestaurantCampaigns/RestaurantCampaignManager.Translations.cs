using ECafe.Application.DTOs.RestaurantCampaigns;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;

namespace ECafe.Application.Services.RestaurantCampaigns;

public sealed partial class RestaurantCampaignManager
{
    /// <summary>Yalnız EN/RU variantlarını normallaşdırır; boş sahələr fallback olur, dublikat və naməlum dil atomik yazıdan əvvəl rədd edilir.</summary>
    private static IReadOnlyList<CampaignTranslation>? NormalizeTranslations(IReadOnlyList<CampaignTranslation>? input)
    {
        if (input == null) return null;
        if (input.Count > TranslationPolicy.Languages.Count - 1) throw Invalid();
        var result = new List<CampaignTranslation>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in input)
        {
            if (value == null || value.LanguageCode == TranslationPolicy.DefaultLanguage ||
                !TranslationPolicy.Languages.Contains(value.LanguageCode) || !seen.Add(value.LanguageCode)) throw Invalid();
            var text = RestaurantCampaignPolicy.NormalizeTranslation(value.Title, value.Body);
            if (text.Title != null || text.Body != null) result.Add(new(value.LanguageCode, text.Title, text.Body));
        }
        return result.OrderBy(value => value.LanguageCode, StringComparer.Ordinal).ToArray();
    }

    /// <summary>Əsas AZ sətrini və verilmiş əlavə dilləri mövcud kolleksiya qaydası ilə eyni kampaniya transaction-ında saxlayır; null əvvəlki variantları qoruyur.</summary>
    private static void ApplyTranslations(RestaurantCampaign campaign, IReadOnlyList<CampaignTranslation>? translations)
        => ContentTranslationCollectionPolicy.Apply(campaign.Translations,
            translations?.Select(value => new RestaurantCampaignTranslation
            {
                LanguageId = TranslationPolicy.LanguageId(value.LanguageCode), Title = value.Title, Body = value.Body
            }),
            new RestaurantCampaignTranslation { Title = campaign.Title, Body = campaign.Body }, CopyTranslation);

    /// <summary>Mətnləri köçürür; dil açarı, reviziya və kampaniya aidiyyətini kolleksiya və EF əlaqəsi idarə edir.</summary>
    private static void CopyTranslation(RestaurantCampaignTranslation source, RestaurantCampaignTranslation target)
    {
        target.Title = source.Title;
        target.Body = source.Body;
    }

    /// <summary>Menecer redaktoruna yalnız saxlanmış əlavə mətnləri dilə görə sabit sırada verir; cari UI dili əsas mətnləri dəyişmir.</summary>
    private static IReadOnlyList<CampaignTranslation> TranslationEntries(RestaurantCampaign campaign)
        => campaign.Translations.Where(row => TranslationPolicy.IsAdditionalLanguageId(row.LanguageId) &&
                (row.Title != null || row.Body != null))
            .OrderBy(row => row.LanguageId)
            .Select(row => new CampaignTranslation(TranslationPolicy.Code((LanguageCode)row.LanguageId), row.Title, row.Body)).ToArray();
}
