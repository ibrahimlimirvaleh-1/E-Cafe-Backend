using ECafe.Application.Common.Errors;
using ECafe.Application.Services.Localization;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using System.Text.Json;
using Xunit;

namespace ECafe.Tests;

public sealed class RestaurantCampaignLocalizationTests(TranslationBootstrap bootstrap) : IClassFixture<TranslationBootstrap>
{
    [Theory]
    [InlineData("az")]
    [InlineData("en")]
    [InlineData("ru")]
    public void FrontendCampaignMessagesAreExactCentralCatalogEntries(string language)
    {
        var assembly = typeof(TranslationBootstrap).Assembly;
        var name = Assert.Single(assembly.GetManifestResourceNames(), value => value.EndsWith(".restaurant-campaigns-ui.server.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var data = JsonDocument.Parse(stream);
        var entries = data.RootElement.EnumerateObject().ToArray();
        Assert.Equal(51, entries.Length);
        foreach (var entry in entries)
        {
            Assert.StartsWith("ui.restaurantCampaigns.", entry.Name);
            var text = entry.Value.GetProperty(language).GetString();
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.Equal(text, bootstrap.Snapshot.ForLanguage(language).Messages[entry.Name]);
            var placeholders = TranslationPolicy.Placeholders(entry.Value.GetProperty("az").GetString()!);
            Assert.True(placeholders.SetEquals(TranslationPolicy.Placeholders(text!)), entry.Name);
        }
    }

    [Theory]
    [InlineData("az", "Şəkil yüklənmədi. Kampaniyanın saxlanması göndərilmədi. Şəkli yoxlayıb yenidən cəhd edin.")]
    [InlineData("en", "The image could not be uploaded. No campaign save request was sent. Check the image and try again.")]
    [InlineData("ru", "Не удалось загрузить изображение. Запрос на сохранение акции не отправлен. Проверьте изображение и повторите попытку.")]
    public void UploadFailureExplainsThatNoCampaignSaveWasSent(string language, string expected)
    {
        Assert.Equal(expected, bootstrap.Snapshot.ForLanguage(language).Messages["ui.restaurantCampaigns.uploadFailed"]);
    }

    [Theory]
    [InlineData("az")]
    [InlineData("en")]
    [InlineData("ru")]
    public void EveryCampaignErrorHasTranslatedCentralMessage(string language)
    {
        foreach (var code in new[] { ErrorCode.CampaignInvalid, ErrorCode.CampaignNotFound, ErrorCode.CampaignChanged, ErrorCode.CampaignRequestConflict })
        {
            Assert.False(string.IsNullOrWhiteSpace(bootstrap.Snapshot.ForLanguage(language).Messages["api.error." + code]));
            Assert.True(ErrorMessageProvider.DefaultMessages.ContainsKey(code));
        }
    }
}
