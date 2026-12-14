using System.Text.Json;
using ECafe.Application.Services.Localization;
using Xunit;

namespace ECafe.Tests;

public sealed class ReservationOrderConversionLocalizationTests
{
    [Theory]
    [InlineData("az", "Müştərinin təsdiqi")]
    [InlineData("en", "Customer confirmation")]
    [InlineData("ru", "Подтверждение клиента")]
    public void CustomerConfirmationLabelDoesNotExposeInternalStageNames(string language, string expected)
    {
        var messages = new TranslationBootstrap().Snapshot.ForLanguage(language).Messages;
        Assert.Equal(expected, messages["ui.orderConversion.consentStage"]);
    }

    [Theory]
    [InlineData("az")]
    [InlineData("en")]
    [InlineData("ru")]
    public void ConversionUiKeysArePublishedExactlyInAllLanguages(string language)
    {
        var assembly = typeof(TranslationBootstrap).Assembly;
        var name = Assert.Single(assembly.GetManifestResourceNames(), row => row.EndsWith(".reservation-order-conversion-ui.server.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var document = JsonDocument.Parse(stream);
        var entries = document.RootElement.EnumerateObject().ToArray();
        Assert.Equal(57, entries.Length);
        var messages = new TranslationBootstrap().Snapshot.ForLanguage(language).Messages;
        foreach (var entry in entries)
        {
            Assert.StartsWith("ui.orderConversion.", entry.Name);
            var text = entry.Value.GetProperty(language).GetString();
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.Equal(text, messages[entry.Name]);
            Assert.DoesNotContain("<script", text, StringComparison.OrdinalIgnoreCase);
        }
    }
}
