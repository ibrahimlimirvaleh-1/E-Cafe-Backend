using ECafe.Domain.Policies;

namespace ECafe.Application.DTOs.RestaurantCampaigns;

public sealed record CampaignLimits(int TitleMaxLength, int BodyMaxLength)
{
    public IReadOnlyList<string> TranslationLanguages => TranslationPolicy.Languages;
    public string DefaultLanguageCode => TranslationPolicy.DefaultLanguage;
}
