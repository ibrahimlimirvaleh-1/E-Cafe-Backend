using ECafe.Application.Services.Localization;
using ECafe.Domain.Policies;
using Xunit;

namespace ECafe.Tests;

public sealed class ReservationPreselectionCompletionLocalizationTests
{
    [Fact]
    public void InitialSelectionMessagesHaveThreeLanguagesAndMatchingPlaceholders()
    {
        var messages = new TranslationBootstrap().Snapshot.Entries;
        var keys = messages.Where(row => row.Key.StartsWith("ui.reservationCreate.", StringComparison.Ordinal)).ToList();
        Assert.Equal(38, keys.Count);
        Assert.All(keys, row =>
        {
            Assert.All(new[] { row.Value.Az, row.Value.En, row.Value.Ru }, value => Assert.False(string.IsNullOrWhiteSpace(value)));
            Assert.True(TranslationPolicy.Placeholders(row.Value.Az).SetEquals(TranslationPolicy.Placeholders(row.Value.En)));
            Assert.True(TranslationPolicy.Placeholders(row.Value.Az).SetEquals(TranslationPolicy.Placeholders(row.Value.Ru)));
        });
        Assert.DoesNotContain("activation remain", messages["ui.orderConversion.future"].En, StringComparison.OrdinalIgnoreCase);
    }
}
