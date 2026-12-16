using System.Globalization;
using ECafe.Application.DTOs.RestaurantCampaigns;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Moq;
using Xunit;
using static ECafe.Tests.RestaurantCampaignFixture;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task CampaignTranslationCreateReplayAndConcurrentEditAreAtomic()
    {
        await using var database = await Database.CreateAsync();
        await using (var seed = new RestaurantCampaignFixture(database.Context())) await seed.SeedAsync();
        var request = RestaurantCampaignTranslationTests.Request();
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            await using var f = new RestaurantCampaignFixture(database.Context());
            return await f.Service.CreateAsync(RestaurantId, request, default);
        }));
        Assert.Single(results.Select(result => result.Id).Distinct());
        var id = results[0].Id;
        var errors = await Task.WhenAll(Enumerable.Range(0, 2).Select(async index =>
        {
            await using var f = new RestaurantCampaignFixture(database.Context());
            return await AttemptAsync(() => f.Service.UpdateAsync(RestaurantId, id,
                new(1, "Base", "Body", null, [new("en", "Winner " + index, null)]), default));
        }));
        Assert.Single(errors, error => error == null);
        Assert.Equal(ErrorCode.CampaignChanged, Assert.IsType<BusinessRuleException>(Assert.Single(errors, error => error != null)).Code);
        await using var read = new RestaurantCampaignFixture(database.Context());
        var current = await read.Service.GetAsync(RestaurantId, id, default);
        Assert.Equal(2, current.Version);
        Assert.StartsWith("Winner ", Assert.Single(current.Translations!).Title);
        Assert.Equal(3, await read.Db.RestaurantCampaignTranslations.CountAsync());
        Assert.Equal(2, await read.Db.OutboxEvents.CountAsync());
    }

    [StockPostgresFact]
    public async Task CampaignTranslationAuditFailureRollsBackAllTextAndVersionChanges()
    {
        await using var database = await Database.CreateAsync();
        await using (var seed = new RestaurantCampaignFixture(database.Context())) await seed.SeedAsync();
        var audit = new Mock<IAuditLogService>();
        audit.Setup(row => row.RecordRestaurantActionAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<object>(),
            It.IsAny<string>(), It.IsAny<long?>(), It.IsAny<string>())).ThrowsAsync(new InvalidOperationException("Synthetic audit failure"));
        var request = RestaurantCampaignTranslationTests.Request();
        await using (var failing = new RestaurantCampaignFixture(database.Context(), audit.Object))
            await Assert.ThrowsAsync<InvalidOperationException>(() => failing.Service.CreateAsync(RestaurantId, request, default));
        await using (var empty = database.Context())
        {
            Assert.Empty(await empty.RestaurantCampaigns.ToListAsync());
            Assert.Empty(await empty.RestaurantCampaignTranslations.ToListAsync());
            Assert.Empty(await empty.OutboxEvents.ToListAsync());
        }
        int id;
        await using (var retry = new RestaurantCampaignFixture(database.Context()))
            id = (await retry.Service.CreateAsync(RestaurantId, request, default)).Id;
        await using (var failing = new RestaurantCampaignFixture(database.Context(), audit.Object))
            await Assert.ThrowsAsync<InvalidOperationException>(() => failing.Service.UpdateAsync(RestaurantId, id,
                new(1, "Wrong base", "Wrong body", null, [new("ru", "Wrong translation", null)]), default));
        await using var read = new RestaurantCampaignFixture(database.Context());
        var unchanged = await read.Service.GetAsync(RestaurantId, id, default);
        Assert.Equal(1, unchanged.Version);
        Assert.Equal("Base title", unchanged.Title);
        Assert.Equal("English title", unchanged.Translations!.Single(row => row.LanguageCode == "en").Title);
        Assert.Equal("Russian body", unchanged.Translations!.Single(row => row.LanguageCode == "ru").Body);
        Assert.Single(await read.Db.OutboxEvents.ToListAsync());
    }

    [StockPostgresFact]
    public async Task CampaignTranslationMigrationBackfillsBaseAndPublicSqlFallbackWorks()
    {
        await using var database = await Database.CreateAsync();
        int id;
        await using (var seed = new RestaurantCampaignFixture(database.Context()))
        {
            await seed.SeedAsync();
            id = (await seed.Service.CreateAsync(RestaurantId, RestaurantCampaignTranslationTests.Request(), default)).Id;
            await seed.Service.SetPublishedAsync(RestaurantId, id, new(1), true, default);
        }
        await using (var db = database.Context())
        {
            var migration = new AddRestaurantCampaignTranslations { ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL" };
            var generator = db.GetService<IMigrationsSqlGenerator>();
            foreach (var command in generator.Generate(migration.DownOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
            Assert.Equal("Base title", (await db.RestaurantCampaigns.SingleAsync()).Title);
            foreach (var command in generator.Generate(migration.UpOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
            var baseline = Assert.Single(await db.RestaurantCampaignTranslations.ToListAsync());
            Assert.Equal("Base title", baseline.Title);
            Assert.Equal("Base body", baseline.Body);
            Assert.False(db.Database.HasPendingModelChanges());
        }
        await using var f = new RestaurantCampaignFixture(database.Context());
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            Assert.Equal("Base title", Assert.Single((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items).Title);
            await f.Service.UpdateAsync(RestaurantId, id, new(2, "Base title", "Base body", null,
                [new("en", "Live translation", null)]), default);
            var localized = Assert.Single((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items);
            Assert.Equal("Live translation", localized.Title);
            Assert.Equal("Base body", localized.Body);
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }
}
