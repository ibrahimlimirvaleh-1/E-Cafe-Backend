using System.Text.Json;
using ECafe.Application.Common.Configuration;
using ECafe.Application.Services.Localization.Abstract;
using ECafe.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace ECafe.Infrastructure.Services.Campaigns;

public sealed class CampaignEmailComposer(ECafeDbContext context, IConfiguration configuration,
    CampaignEmailPreferences preferences, ITranslationService translations)
{
    public async Task<CampaignEmailMessage> ComposeAsync(int publicationId, int userId, string language, CancellationToken token)
    {
        var publication = await context.CampaignPublications.AsNoTracking().Where(row => row.Id == publicationId)
            .Select(row => new { row.SnapshotJson, row.CampaignId, row.Campaign.RestaurantId }).SingleAsync(token);
        var recipient = await context.Users.AsNoTracking().Where(row => row.Id == userId).Select(row => row.Email).SingleAsync(token);
        var snapshot = JsonSerializer.Deserialize<CampaignPublicationSnapshot>(publication.SnapshotJson)
            ?? throw new InvalidOperationException("Invalid publication snapshot.");
        var text = snapshot.Localize(language);
        var messages = (await translations.GetPublishedAsync(token)).ForLanguage(language).Messages;
        var origin = TrustedOrigin();
        var viewUrl = $"{origin}/restaurants/{publication.RestaurantId}#campaign-{publication.CampaignId}";
        var unsubscribeUrl = $"{origin}/campaign-email/unsubscribe#token={Uri.EscapeDataString(preferences.CreateUnsubscribeToken(userId))}";
        // Mövcud mail xidməti plain-text MIME yaradır; müəllif mətni HTML və URL kimi icra edilmir.
        return new(recipient, text.Title,
            $"{snapshot.RestaurantName}\n\n{text.Body}\n\n{messages["campaign.email.view"]}\n{viewUrl}\n\n{messages["campaign.email.unsubscribe"]}\n{unsubscribeUrl}");
    }

    /// <summary>Linkləri yalnız serverin etibarlı frontend origin-inə bağlayır; request host və menecer URL-i istifadə olunmur.</summary>
    private string TrustedOrigin()
    {
        if (!Uri.TryCreate(configuration[AuthenticationConfigurationKeys.FrontendBaseUrl], UriKind.Absolute, out var uri) ||
            uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.AbsolutePath != "/" ||
            (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
            throw new InvalidOperationException("A trusted Frontend:BaseUrl origin is required for campaign email.");
        return uri.GetLeftPart(UriPartial.Authority);
    }
}
