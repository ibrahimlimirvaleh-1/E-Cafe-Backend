using System.Text.RegularExpressions;
using ECafe.Application.Services.Localization;
using Xunit;

namespace ECafe.Tests;

public sealed class PublicRestaurantCatalogLocalizationTests
{
    [Theory]
    [InlineData("az", "Hazırda açıqdır", "Restoran qrupu / brend")]
    [InlineData("en", "Open now", "Restaurant group / brand")]
    [InlineData("ru", "Открыто сейчас", "Группа ресторанов / бренд")]
    public void FilterUiAndErrorsHaveMatchingCentralMessages(string language, string openNow, string group)
    {
        var snapshot = new TranslationBootstrap().Snapshot;
        var messages = snapshot.ForLanguage(language).Messages;
        Assert.Equal(openNow, messages["ui.catalogFilters.openNow"]);
        Assert.Equal(group, messages["ui.catalogFilters.group"]);
        Assert.False(string.IsNullOrWhiteSpace(messages["api.error.CatalogDepositAmountInvalid"]));
        var keys = messages.Keys.Where(key => key.StartsWith("ui.catalogFilters.", StringComparison.Ordinal)).Order().ToArray();
        Assert.Equal(37, keys.Length);
        foreach (var other in new[] { "az", "en", "ru" })
        {
            var translated = snapshot.ForLanguage(other).Messages;
            Assert.Equal(keys, translated.Keys.Where(key => key.StartsWith("ui.catalogFilters.", StringComparison.Ordinal)).Order().ToArray());
            foreach (var key in keys)
            {
                Assert.False(string.IsNullOrWhiteSpace(translated[key]));
                Assert.Equal(Placeholders(messages[key]), Placeholders(translated[key]));
            }
        }
    }

    /// <summary>Hər dilin eyni interpolasiya arqumentlərini saxladığını yoxlamaq üçün placeholder-ləri ayırır.</summary>
    private static string[] Placeholders(string text)
        => Regex.Matches(text, @"\{\{\w+\}\}").Select(match => match.Value).Order().ToArray();
}
