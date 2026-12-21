using System.Text.Json;
using ECafe.Application;
using ECafe.Application.DTOs.TablePanorama;
using ECafe.Application.Services.ImageProcessing.Abstract;
using ECafe.Application.Services.Localization;
using ECafe.Domain.Policies;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ECafe.Tests;

public sealed class TablePanoramaContractTests
{
    [Theory]
    [InlineData(typeof(TablePanoramaSettingRequest))]
    [InlineData(typeof(TablePanoramaSaveRequest))]
    [InlineData(typeof(TablePanoramaDeleteRequest))]
    public void MutationFieldsCannotSilentlyDefaultWhenOmitted(Type request)
        => Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("{}", request, new JsonSerializerOptions(JsonSerializerDefaults.Web)));

    [Fact]
    public void PanoramaAndOrdinaryImagesShareTheSameBoundedSingleton()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddApplication();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        Assert.Same(provider.GetRequiredService<IImageProcessingService>(), scope.ServiceProvider.GetRequiredService<IPanoramaImageService>());
    }

    [Fact]
    public void PanoramaCopyAndApiErrorsHaveAllThreeLanguagesAndValidPlaceholders()
    {
        var entries = new TranslationBootstrap().Snapshot.Entries;
        var copy = entries.Where(pair => pair.Key.StartsWith("ui.tablePanorama.", StringComparison.Ordinal) ||
            pair.Key.StartsWith("api.error.TablePanorama", StringComparison.Ordinal)).ToArray();
        Assert.Equal(83, copy.Length);
        foreach (var pair in copy)
        {
            TranslationPolicy.ValidateText(pair.Value);
            Assert.False(string.IsNullOrWhiteSpace(pair.Value.Az));
            Assert.False(string.IsNullOrWhiteSpace(pair.Value.En));
            Assert.False(string.IsNullOrWhiteSpace(pair.Value.Ru));
        }
    }
}
