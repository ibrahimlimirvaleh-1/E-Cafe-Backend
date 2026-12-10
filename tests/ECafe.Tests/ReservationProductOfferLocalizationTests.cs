using System.Text.Json;
using ECafe.Application.Services.Localization;
using Xunit;

namespace ECafe.Tests;

public sealed class ReservationProductOfferLocalizationTests(TranslationBootstrap bootstrap) : IClassFixture<TranslationBootstrap>
{
    [Theory]
    [InlineData("az")]
    [InlineData("en")]
    [InlineData("ru")]
    public void AllArrivalOfferUiKeysArePublishedWithoutTechnicalFallback(string language)
    {
        var assembly = typeof(TranslationBootstrap).Assembly;
        var name = Assert.Single(assembly.GetManifestResourceNames(), value => value.EndsWith(".reservation-arrival-offer-ui.server.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var resource = JsonDocument.Parse(stream);
        var entries = resource.RootElement.EnumerateObject().ToArray();
        Assert.Equal(71, entries.Length);
        foreach (var row in entries)
        {
            Assert.StartsWith("ui.arrivalOffer.", row.Name);
            var text = row.Value.GetProperty(language).GetString();
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.Equal(text, bootstrap.Snapshot.ForLanguage(language).Messages[row.Name]);
            Assert.DoesNotContain("<script", text, StringComparison.OrdinalIgnoreCase);
        }
    }
}
