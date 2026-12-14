using System.Text.Json;
using ECafe.Application.Services.Localization;
using ECafe.Domain.Policies;
using Xunit;

namespace ECafe.Tests;

public sealed class CustomerPreselectionLocalizationTests(TranslationBootstrap bootstrap) : IClassFixture<TranslationBootstrap>
{
    private const string Prefix = "ui.customerPreselection.";
    private const string ResourceSuffix = ".customer-preselection-ui.server.json";

    [Theory]
    [InlineData("az")]
    [InlineData("en")]
    [InlineData("ru")]
    public void CustomerMessagesArePublishedExactlyInEveryLanguage(string language)
    {
        using var resource = ReadResource();
        var entries = resource.RootElement.EnumerateObject().ToArray();
        Assert.Equal(38, entries.Length);
        foreach (var entry in entries)
        {
            Assert.StartsWith(Prefix, entry.Name);
            var text = entry.Value.GetProperty(language).GetString();
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.Equal(text, bootstrap.Snapshot.ForLanguage(language).Messages[entry.Name]);
            Assert.DoesNotContain("<script", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void CustomerMessagesHaveUniqueKeysAndMatchingPlaceholders()
    {
        var assembly = typeof(TranslationBootstrap).Assembly;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in assembly.GetManifestResourceNames()
                     .Where(name => name.Contains("Localization.Resources.", StringComparison.Ordinal) &&
                                    name.EndsWith(".server.json", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var resource = JsonDocument.Parse(stream);
            foreach (var entry in resource.RootElement.EnumerateObject().Where(entry => entry.Name.StartsWith(Prefix, StringComparison.Ordinal)))
            {
                Assert.True(keys.Add(entry.Name), $"Duplicate customer message: {entry.Name}");
                var az = TranslationPolicy.Placeholders(entry.Value.GetProperty("az").GetString()!);
                Assert.True(az.SetEquals(TranslationPolicy.Placeholders(entry.Value.GetProperty("en").GetString()!)), entry.Name);
                Assert.True(az.SetEquals(TranslationPolicy.Placeholders(entry.Value.GetProperty("ru").GetString()!)), entry.Name);
            }
        }
        Assert.Equal(38, keys.Count);
    }

    /// <summary>Yalniz build-e daxil edilmis musteri UI kataloqunu oxuyur; frontend ve canli DB asilligi yaratmir.</summary>
    private static JsonDocument ReadResource()
    {
        var assembly = typeof(TranslationBootstrap).Assembly;
        var name = Assert.Single(assembly.GetManifestResourceNames(), name => name.EndsWith(ResourceSuffix, StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        return JsonDocument.Parse(stream);
    }
}
