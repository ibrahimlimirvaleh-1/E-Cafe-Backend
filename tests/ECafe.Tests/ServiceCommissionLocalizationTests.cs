using System.Text.Json;
using ECafe.Application.Services.Localization;
using ECafe.Domain.Policies;
using Xunit;

namespace ECafe.Tests;

public sealed class ServiceCommissionLocalizationTests
{
    [Fact]
    public void CommissionCopyIsAvailableInAllThreeLanguagesFromRuntimeCatalog()
    {
        var assembly = typeof(TranslationBootstrap).Assembly;
        using var stream = assembly.GetManifestResourceStream(assembly.GetManifestResourceNames()
            .Single(name => name.EndsWith("service-commission-ui.server.json", StringComparison.Ordinal)))!;
        using var resource = JsonDocument.Parse(stream);
        var expected = resource.RootElement.EnumerateObject().ToArray();
        Assert.Equal(9, expected.Length);
        Assert.Equal(9, expected.Select(entry => entry.Name).Distinct(StringComparer.Ordinal).Count());

        var snapshot = new TranslationBootstrap().Snapshot;
        foreach (var entry in expected)
        {
            var actual = snapshot.Entries[entry.Name];
            TranslationPolicy.ValidateText(actual);
            var copy = new[] { actual.Az, actual.En, actual.Ru };
            Assert.All(copy, text => Assert.False(string.IsNullOrWhiteSpace(text)));
            Assert.Equal(new[] { entry.Value.GetProperty("az").GetString(),
                entry.Value.GetProperty("en").GetString(), entry.Value.GetProperty("ru").GetString() }, copy);
        }
    }
}
