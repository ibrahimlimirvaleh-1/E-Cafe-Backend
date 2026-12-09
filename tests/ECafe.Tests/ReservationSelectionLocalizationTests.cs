using System.Text.Json;
using ECafe.Application.Services.Localization;
using Xunit;

namespace ECafe.Tests;

public sealed class ReservationSelectionLocalizationTests(TranslationBootstrap bootstrap) : IClassFixture<TranslationBootstrap>
{
    [Theory]
    [InlineData("az")]
    [InlineData("en")]
    [InlineData("ru")]
    public void AllUiKeysArePublishedExactlyWithSafeInterpolation(string language)
    {
        using var resource = Resource("reservation-selection-ui.server.json");
        var entries = resource.RootElement.EnumerateObject().ToArray();
        Assert.Equal(63, entries.Length);
        Assert.All(entries, row =>
        {
            Assert.StartsWith("ui.reservationSelection.", row.Name);
            var text = row.Value.GetProperty(language).GetString();
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.Equal(text, bootstrap.Snapshot.ForLanguage(language).Messages[row.Name]);
            Assert.DoesNotContain("<script", text, StringComparison.OrdinalIgnoreCase);
        });
        Assert.Contains("{{count}}", bootstrap.Snapshot.ForLanguage(language).Messages["ui.reservationSelection.version"]);
    }

    [Theory]
    [InlineData("az")]
    [InlineData("en")]
    [InlineData("ru")]
    public void EverySelectionErrorHasLocalizedNonTechnicalText(string language)
    {
        foreach (var code in new[] { "PreselectionRevisionConflict", "PreselectionRequestConflict", "PreselectionReadOnly",
                     "PreselectionItemUnavailable", "PreselectionRequestNotFound", "PreselectionRequestInvalid" })
        {
            var text = bootstrap.Snapshot.ForLanguage(language).Messages["api.error." + code];
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.DoesNotContain(code, text, StringComparison.Ordinal);
        }
    }

    /// <summary>Yalniz build-e daxil edilmis merkezi resursu oxuyur; frontend fayli ve canli DB asilligi yoxdur.</summary>
    private static JsonDocument Resource(string suffix)
    {
        var assembly = typeof(TranslationBootstrap).Assembly;
        var name = Assert.Single(assembly.GetManifestResourceNames(), row => row.EndsWith('.' + suffix, StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        return JsonDocument.Parse(stream);
    }
}
