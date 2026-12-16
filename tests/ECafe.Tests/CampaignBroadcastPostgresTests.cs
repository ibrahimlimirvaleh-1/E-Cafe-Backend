using System.Globalization;
using ECafe.Application.Services;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Features.MobileApp;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Migrations;
using ECafe.Infrastructure.Services.Campaigns;
using ECafe.Infrastructure.Services.Realtime;
using ECafe.Infrastructure.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Moq;
using Xunit;
using static ECafe.Tests.RestaurantCampaignFixture;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task CampaignFanoutFailureRollsBackRecipientsNotificationsAndCursorThenResumesSamePublication()
    {
        await using var database = await Database.CreateAsync();
        await using (var f = new RestaurantCampaignFixture(database.Context()))
        {
            await f.SeedAsync();
            await CampaignBroadcastTests.SeedAudienceAsync(f.Db);
            var created = await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request(), default);
            await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(1), true, default);
        }
        await using (var failing = database.Context(new FailingSave()))
            await Assert.ThrowsAsync<DbUpdateException>(() => CampaignBroadcastTests.Processor(failing, Mock.Of<IEmailService>(), TimeProvider.System).ExpandAsync(100, default));
        await using var retry = database.Context(new RealtimeOutboxInterceptor());
        Assert.Empty(await retry.Notifications.ToListAsync());
        Assert.Empty(await retry.CampaignBroadcastRecipients.ToListAsync());
        Assert.Equal(0, (await retry.CampaignPublications.SingleAsync()).CursorUserId);
        Assert.Equal(3, await CampaignBroadcastTests.Processor(retry, Mock.Of<IEmailService>(), TimeProvider.System).ExpandAsync(100, default));
        Assert.Equal(3, await retry.Notifications.CountAsync());
        Assert.Single(await retry.CampaignPublications.ToListAsync());
    }

    [StockPostgresFact]
    public async Task CampaignBroadcastParallelPublishAndFanoutCreateOnePublicationAndRecipientPerUser()
    {
        await using var database = await Database.CreateAsync();
        int id;
        await using (var f = new RestaurantCampaignFixture(database.Context()))
        {
            await f.SeedAsync();
            await CampaignBroadcastTests.SeedAudienceAsync(f.Db);
            id = (await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTranslationTests.Request(), default)).Id;
        }
        var publishes = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            await using var f = new RestaurantCampaignFixture(database.Context());
            return await AttemptAsync(() => f.Service.SetPublishedAsync(RestaurantId, id, new(1), true, default));
        }));
        Assert.Single(publishes, error => error == null);
        Assert.All(publishes.Where(error => error != null), error => Assert.Equal(ErrorCode.CampaignChanged, Assert.IsType<BusinessRuleException>(error).Code));
        var mail = new Mock<IEmailService>();
        var expanded = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            await using var db = database.Context(new RealtimeOutboxInterceptor());
            return await CampaignBroadcastTests.Processor(db, mail.Object, TimeProvider.System).ExpandAsync(1, default);
        }));
        // SKIP LOCKED qəsdən gözləmir; qalan səhifəni növbəti worker dövrləri tamamlayır.
        await using (var db = database.Context(new RealtimeOutboxInterceptor()))
        {
            var processor = CampaignBroadcastTests.Processor(db, mail.Object, TimeProvider.System);
            for (var index = 0; index < 4; index++) await processor.ExpandAsync(1, default);
            Assert.Single(await db.CampaignPublications.ToListAsync());
            Assert.Equal(3, await db.CampaignBroadcastRecipients.CountAsync());
            Assert.Equal(3, await db.Notifications.CountAsync());
            Assert.Equal(3, await db.OutboxEvents.CountAsync(row => row.EventType == "NotificationRealtimeRequested"));
            Assert.Equal(3, await db.OutboxEvents.CountAsync(row => row.EventType == "MobilePushRequested"));
        }
        var emails = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            await using var db = database.Context();
            return await CampaignBroadcastTests.Processor(db, mail.Object, TimeProvider.System).SendEmailsAsync(1, default);
        }));
        Assert.Equal(3, emails.Sum());
        mail.Verify(row => row.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(3));
        await using var read = database.Context();
        Assert.All(await read.CampaignBroadcastRecipients.ToListAsync(), row => Assert.NotNull(row.EmailSentAt));
    }

    [StockPostgresFact]
    public async Task CampaignBroadcastAuditFailureRollsBackPublicationWithCampaignAndRetryCreatesOneRoot()
    {
        await using var database = await Database.CreateAsync();
        int id;
        await using (var f = new RestaurantCampaignFixture(database.Context()))
        {
            await f.SeedAsync();
            id = (await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request(), default)).Id;
        }
        var audit = new Mock<IAuditLogService>();
        audit.Setup(row => row.RecordRestaurantActionAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<object>(),
            It.IsAny<string>(), It.IsAny<long?>(), It.IsAny<string>())).ThrowsAsync(new InvalidOperationException("Synthetic audit failure"));
        await using (var failing = new RestaurantCampaignFixture(database.Context(), audit.Object))
            await Assert.ThrowsAsync<InvalidOperationException>(() => failing.Service.SetPublishedAsync(RestaurantId, id, new(1), true, default));
        await using (var db = database.Context())
        {
            Assert.Empty(await db.CampaignPublications.ToListAsync());
            var campaign = await db.RestaurantCampaigns.SingleAsync();
            Assert.False(campaign.IsPublished);
            Assert.Equal(1, campaign.Version);
            Assert.Null(campaign.PublicationVersion);
        }
        await using var retry = new RestaurantCampaignFixture(database.Context());
        await retry.Service.SetPublishedAsync(RestaurantId, id, new(1), true, default);
        Assert.Single(await retry.Db.CampaignPublications.ToListAsync());
    }

    [StockPostgresFact]
    public async Task CampaignBroadcastMobileMembershipUsesRealSqlAndRevocationStillSuppressesDelivery()
    {
        await using var database = await Database.CreateAsync();
        await using var f = new RestaurantCampaignFixture(database.Context());
        await f.SeedAsync();
        await CampaignBroadcastTests.SeedAudienceAsync(f.Db);
        var created = await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request(), default);
        await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(1), true, default);
        await CampaignBroadcastTests.Processor(f.Db, Mock.Of<IEmailService>(), TimeProvider.System).ExpandAsync(100, default);
        var protection = new EphemeralDataProtectionProvider();
        var project = Guid.NewGuid();
        f.Db.MobilePushInstallations.Add(new MobilePushInstallation
        {
            Id = Guid.NewGuid(), UserId = 101, SessionId = "customer-test", ExpoProjectId = project, TokenHash = new string('C', 64),
            ProtectedToken = protection.CreateProtector("ECafe.MobilePush.InstallationToken.v1").Protect("ExpoPushToken[syntheticcampaignsqltest]"),
            IsActive = true, RegisteredAt = DateTime.UtcNow
        });
        await f.Db.SaveChangesAsync();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MobileApp:PushDeliveryReady"] = "true", ["MobileApp:ExpoProjectId"] = project.ToString()
        }).Build();
        var transport = new Mock<IExpoPushTransport>();
        var processor = new MobilePushDeliveryProcessor(f.Db, config, protection, transport.Object);
        await processor.ExpandOutboxAsync(100, default);
        Assert.Single(await f.Db.MobilePushDeliveries.ToListAsync());
        (await f.Db.UserRefreshTokens.SingleAsync(row => row.UserId == 101)).RevokedAt = DateTime.UtcNow;
        await f.Db.SaveChangesAsync();
        await processor.SendPendingAsync(100, default);
        transport.Verify(row => row.SendLocalizedAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Equal(ECafe.Domain.Enums.MobilePushDeliveryStatus.Suppressed, (await f.Db.MobilePushDeliveries.SingleAsync()).Status);
    }

    [StockPostgresFact]
    public async Task CampaignDiscoveryUsesRealSqlForLatestPublicationCountAndLocalizedFallback()
    {
        await using var database = await Database.CreateAsync();
        await using var f = new RestaurantCampaignFixture(database.Context());
        await f.SeedAsync();
        await CampaignBroadcastTests.SeedAudienceAsync(f.Db);
        var first = await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTranslationTests.Request(), default);
        await f.Service.SetPublishedAsync(RestaurantId, first.Id, new(1), true, default);
        var second = await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request(), default);
        await f.Service.SetPublishedAsync(RestaurantId, second.Id, new(1), true, default);
        await f.Service.SetPublishedAsync(RestaurantId, first.Id, new(2), false, default);
        await Task.Delay(10);
        await f.Service.SetPublishedAsync(RestaurantId, first.Id, new(3), true, default);
        var old = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ru");
            var result = await new CampaignDiscovery(f.Db).GetAsync([RestaurantId, RestaurantId + 1, 1001], default);
            var summary = Assert.Single(result).Value;
            Assert.Equal(2, summary.ActiveCount);
            Assert.Equal(first.Id, summary.Latest!.Id);
            Assert.Equal("Base title", summary.Latest.Title);
            Assert.Equal("Russian body", summary.Latest.Body);
        }
        finally { CultureInfo.CurrentUICulture = old; }
    }

    [StockPostgresFact]
    public async Task CampaignPreferencesSerializeFirstInsertAndRejectStaleParallelVersion()
    {
        await using var database = await Database.CreateAsync();
        await using (var f = new RestaurantCampaignFixture(database.Context()))
        {
            await f.SeedAsync();
            await CampaignBroadcastTests.SeedAudienceAsync(f.Db);
        }
        var errors = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            await using var db = database.Context();
            var preferences = new CampaignEmailPreferences(db, new HttpContextAccessor { HttpContext = CampaignBroadcastTests.CustomerHttp() },
                new EphemeralDataProtectionProvider(), TimeProvider.System);
            return await AttemptAsync(() => preferences.SetAsync(new(false, 0), default));
        }));
        Assert.Single(errors, error => error == null);
        Assert.All(errors.Where(error => error != null), error => Assert.Equal(ErrorCode.CampaignChanged, Assert.IsType<BusinessRuleException>(error).Code));
        await using var read = database.Context();
        Assert.False((await read.CampaignEmailPreferences.SingleAsync()).EmailEnabled);
        Assert.Equal(1, (await read.CampaignEmailPreferences.SingleAsync()).Version);
    }

    [StockPostgresFact]
    public async Task CampaignBroadcastMigrationPreservesLegacyContentWithoutRetroactiveBroadcastAndMatchesModel()
    {
        await using var database = await Database.CreateAsync();
        await using var db = database.Context();
        await using (var f = new RestaurantCampaignFixture(db))
        {
            await f.SeedAsync();
            await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request(), default);
            var campaign = await db.RestaurantCampaigns.SingleAsync();
            campaign.IsPublished = true;
            campaign.PublishedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            var migration = new AddCampaignDiscoveryBroadcast { ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL" };
            var generator = db.GetService<IMigrationsSqlGenerator>();
            foreach (var command in generator.Generate(migration.DownOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
            foreach (var command in generator.Generate(migration.UpOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
            db.ChangeTracker.Clear();
            var existing = await db.RestaurantCampaigns.SingleAsync();
            Assert.True(existing.IsPublished);
            Assert.Null(existing.PublicationVersion);
            Assert.Empty(await db.CampaignPublications.ToListAsync());
            Assert.False(db.Database.HasPendingModelChanges());
            Assert.True(await db.Users.AnyAsync(row => row.Id == 1001));
        }
    }
}
