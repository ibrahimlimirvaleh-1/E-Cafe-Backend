using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.RestaurantCampaigns;
using ECafe.Application.Services.RestaurantCampaigns;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static ECafe.Tests.RestaurantCampaignFixture;

namespace ECafe.Tests;

public sealed class RestaurantCampaignTranslationTests
{
    [Theory]
    [InlineData("az", "Base title", "Base body")]
    [InlineData("en", "English title", "Base body")]
    [InlineData("en-US", "English title", "Base body")]
    [InlineData("ru", "Base title", "Russian body")]
    [InlineData("de", "Base title", "Base body")]
    public async Task PublicReadsUseRequestedLanguageWithPerFieldBaseFallback(string language, string title, string body)
    {
        await using var f = new RestaurantCampaignFixture();
        await SeedAsync(f);
        var created = await f.Service.CreateAsync(RestaurantId, Request(), default);
        Assert.Equal("Base title", created.Title);
        Assert.Equal(2, created.Translations!.Count);
        Assert.Empty((await ReadAsync(f.Service, language)).Items);
        await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(1), true, default);
        var result = Assert.Single((await ReadAsync(f.Service, language)).Items);
        Assert.Equal(title, result.Title);
        Assert.Equal(body, result.Body);
        Assert.Equal("Base title", (await f.Service.GetAsync(RestaurantId, created.Id, default)).Title);
        Assert.Equal(["az", "en", "ru"], (await f.Service.PageAsync(RestaurantId, null, default)).Limits.TranslationLanguages);
    }

    [Fact]
    public async Task OmittedTranslationsPreserveAndExplicitEmptyClearsWithoutResurrection()
    {
        await using var f = new RestaurantCampaignFixture();
        await SeedAsync(f);
        var created = await f.Service.CreateAsync(RestaurantId, Request(), default);
        var changed = await f.Service.UpdateAsync(RestaurantId, created.Id, new(1, "New base", "New body", null), default);
        Assert.Equal(2, changed.Translations!.Count);
        var replaced = await f.Service.UpdateAsync(RestaurantId, created.Id,
            new(2, "New base", "New body", null, [new("en", null, "English body")]), default);
        Assert.Equal("en", Assert.Single(replaced.Translations!).LanguageCode);
        Assert.Null(replaced.Translations![0].Title);
        var cleared = await f.Service.UpdateAsync(RestaurantId, created.Id, new(3, "New base", "New body", null, []), default);
        Assert.Empty(cleared.Translations!);
        Assert.Empty((await f.Service.UpdateAsync(RestaurantId, created.Id, new(4, "New base", "New body", null), default)).Translations!);
        var canonical = await f.Db.RestaurantCampaignTranslations.SingleAsync(row => row.LanguageId == TranslationPolicy.DefaultLanguageId);
        Assert.Equal("New base", canonical.Title);
        var stale = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.UpdateAsync(RestaurantId, created.Id,
            new(1, "Stale", "Stale", null, Request().Translations), default));
        Assert.Equal(ErrorCode.CampaignChanged, stale.Code);
    }

    [Fact]
    public async Task RequestFingerprintIncludesNormalizedSortedTranslationsAndLookupReturnsCurrentRawVariants()
    {
        await using var f = new RestaurantCampaignFixture();
        await SeedAsync(f);
        var request = Request();
        var created = await f.Service.CreateAsync(RestaurantId, request, default);
        var replay = request with { Translations = [new("en", " English title ", " "), new("ru", "", " Russian body ")] };
        Assert.Equal(created.Id, (await f.Service.CreateAsync(RestaurantId, replay, default)).Id);
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.CreateAsync(RestaurantId,
            request with { Translations = [new("en", "Different", null)] }, default));
        Assert.Equal(ErrorCode.CampaignRequestConflict, error.Code);
        Assert.Single(await f.Db.RestaurantCampaigns.ToListAsync());
        Assert.Single(await f.Db.OutboxEvents.ToListAsync());
        await f.Service.UpdateAsync(RestaurantId, created.Id,
            new(1, "Changed base", "Body", null, [new("en", "Updated", null)]), default);
        var restored = await f.Service.ByRequestAsync(RestaurantId, request.RequestId, default);
        Assert.Equal("Updated", Assert.Single(restored.Translations!).Title);
        Assert.Equal("Changed base", restored.Title);
        Assert.Equal(created.Id, (await f.Service.CreateAsync(RestaurantId, replay, default)).Id);
    }

    [Fact]
    public async Task LegacyFingerprintAndContentRemainCompatibleWithoutTranslationRows()
    {
        await using var f = new RestaurantCampaignFixture();
        await SeedAsync(f);
        var request = new CampaignCreateRequest(Guid.NewGuid(), "Legacy", "Original", null);
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new { title = request.Title, body = request.Body, fileId = (int?)null }))));
        f.Db.RestaurantCampaigns.Add(new RestaurantCampaign
        {
            RestaurantId = RestaurantId, RequestId = request.RequestId, CreationFingerprint = fingerprint,
            Title = request.Title, Body = request.Body, CreatedAt = DateTime.UtcNow, CreatedByUserId = UserId
        });
        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();
        var replay = await f.Service.CreateAsync(RestaurantId, request with { Translations = [new("en", " ", null)] }, default);
        Assert.Empty(replay.Translations!);
        await f.Service.SetPublishedAsync(RestaurantId, replay.Id, new(1), true, default);
        Assert.Equal("Legacy", Assert.Single((await ReadAsync(f.Service, "ru")).Items).Title);
    }

    [Theory]
    [MemberData(nameof(InvalidTranslations))]
    public async Task InvalidTranslationPayloadCannotPersistPartialCampaign(IReadOnlyList<CampaignTranslation> translations)
    {
        await using var f = new RestaurantCampaignFixture();
        await SeedAsync(f);
        var error = await Assert.ThrowsAsync<BadRequestException>(() => f.Service.CreateAsync(RestaurantId,
            Request() with { Translations = translations }, default));
        Assert.Equal(ErrorCode.CampaignInvalid, error.Code);
        Assert.Empty(await f.Db.RestaurantCampaigns.ToListAsync());
        Assert.Empty(await f.Db.RestaurantCampaignTranslations.ToListAsync());
        Assert.Empty(await f.Db.OutboxEvents.ToListAsync());
    }

    public static TheoryData<IReadOnlyList<CampaignTranslation>> InvalidTranslations => new()
    {
        new CampaignTranslation[] { new("az", "Cannot replace base", null) },
        new CampaignTranslation[] { new("fr", "Unknown", null) },
        new CampaignTranslation[] { new("EN", "Alias", null) },
        new CampaignTranslation[] { new("en-US", "Alias", null) },
        new CampaignTranslation[] { new("en", "First", null), new("en", "Second", null) },
        new CampaignTranslation[] { new("en", "1", null), new("ru", "2", null), new("en", "3", null) },
        new CampaignTranslation[] { null! },
        new CampaignTranslation[] { new(null!, "Missing language", null) },
        new CampaignTranslation[] { new("en", new string('t', 121), null) },
        new CampaignTranslation[] { new("en", null, new string('b', 601)) },
        new CampaignTranslation[] { new("en", "Bad\nTitle", null) },
        new CampaignTranslation[] { new("ru", null, "Bad\0body") }
    };

    [Fact]
    public async Task ForeignRestaurantAndInactiveSessionCannotEditTranslations()
    {
        await using var f = new RestaurantCampaignFixture();
        await SeedAsync(f);
        var created = await f.Service.CreateAsync(RestaurantId, Request(), default);
        f.SetPrincipal(selectedRestaurant: RestaurantId + 1);
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.UpdateAsync(RestaurantId, created.Id,
            new(1, "Base", "Body", null, []), default));
        f.SetPrincipal(version: 2);
        await Assert.ThrowsAsync<UnauthorizedException>(() => f.Service.UpdateAsync(RestaurantId, created.Id,
            new(1, "Base", "Body", null, []), default));
        Assert.Equal(1, (await f.Db.RestaurantCampaigns.SingleAsync()).Version);
        Assert.Equal(3, await f.Db.RestaurantCampaignTranslations.CountAsync());
    }

    [Fact]
    public async Task InactiveLanguageFallsBackButDoesNotHideRowsFromManagerEdits()
    {
        await using var f = new RestaurantCampaignFixture();
        await SeedAsync(f);
        var created = await f.Service.CreateAsync(RestaurantId, Request(), default);
        var language = await f.Db.Languages.SingleAsync(row => row.Code == "en");
        language.IsActive = false;
        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();
        await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(1), true, default);
        Assert.Equal("Base title", Assert.Single((await ReadAsync(f.Service, "en")).Items).Title);
        Assert.Equal(2, (await f.Service.UpdateAsync(RestaurantId, created.Id,
            new(2, "Base title", "Base body", null, Request().Translations), default)).Translations!.Count);
    }

    /// <summary>Əlavə dillərin sabit test FK-larını canlı bazaya toxunmadan fixture-in öz bazasına əlavə edir.</summary>
    private static async Task SeedAsync(RestaurantCampaignFixture f)
    {
        await f.SeedAsync();
        foreach (var code in TranslationPolicy.Languages)
            if (!await f.Db.Languages.AnyAsync(row => row.Code == code))
                f.Db.Languages.Add(new Language { Id = TranslationPolicy.LanguageId(code), Code = code, Name = code });
        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();
    }

    /// <summary>Əsas mətn və qismən EN/RU tərcümələri olan sintetik yaratma niyyəti verir.</summary>
    internal static CampaignCreateRequest Request() => new(Guid.NewGuid(), "Base title", "Base body", null,
        [new("ru", null, "Russian body"), new("en", "English title", null)]);

    /// <summary>Seçilmiş UI dilini yalnız cari async axında dəyişir və nəticədən asılı olmayaraq əvvəlki mədəniyyəti bərpa edir.</summary>
    private static async Task<PublicCampaignPage> ReadAsync(RestaurantCampaignManager service, string language)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            return await service.PublicPageAsync(RestaurantId, null, default);
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }
}
