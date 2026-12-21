using ECafe.Application.Common.Outbox;
using ECafe.Application.Services;
using ECafe.Application.Services.Localization;
using ECafe.Application.Services.Localization.Abstract;
using ECafe.Application.Services.Notification;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Migrations;
using ECafe.Infrastructure.Services;
using ECafe.Infrastructure.Services.Campaigns;
using ECafe.Infrastructure.Services.Realtime;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task Discovery104MigrationPreservesExistingDataWithoutRetroBroadcastAndRejectsLossyDown()
    {
        await using var fixture = await Database.CreateAsync();
        await using var db = fixture.Context();
        var migration = new RestaurantDiscoveryAndSupportDelivery { ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL" };
        var generator = db.GetService<IMigrationsSqlGenerator>();
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            foreach (var command in generator.Generate(migration.DownOperations, db.Model))
                await db.Database.ExecuteSqlRawAsync(command.CommandText);
            await transaction.CommitAsync();
        }
        db.RestaurantContracts.Add(DiscoveryContract());
        await db.SaveChangesAsync();
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            foreach (var command in generator.Generate(migration.UpOperations, db.Model))
                await db.Database.ExecuteSqlRawAsync(command.CommandText);
            await transaction.CommitAsync();
        }
        Assert.NotNull((await db.RestaurantDiscoveries.SingleAsync()).CompletedAt);
        Assert.Empty(await db.Notifications.ToListAsync());
        Assert.True(await db.Users.AnyAsync(row => row.Id == 1001));
        Assert.False(db.Database.HasPendingModelChanges());
        await Assert.ThrowsAsync<Npgsql.PostgresException>(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            foreach (var command in generator.Generate(migration.DownOperations, db.Model))
                await db.Database.ExecuteSqlRawAsync(command.CommandText);
        });
        Assert.Single(await db.RestaurantDiscoveries.ToListAsync());
    }

    [StockPostgresFact]
    public async Task Discovery104ConcurrentRestaurantAndContractActivationCannotLoseTheFirstEvent()
    {
        await using var fixture = await Database.CreateAsync();
        await using (var db = fixture.Context())
        {
            (await db.Restaurants.SingleAsync()).IsActive = false;
            var contract = DiscoveryContract();
            contract.StatusId = 6001;
            db.RestaurantContracts.Add(contract);
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync(RestaurantDiscovery104Sql.InstallSql);
        }
        await Task.WhenAll(Task.Run(async () =>
        {
            await using var db = fixture.Context();
            (await db.Restaurants.SingleAsync()).IsActive = true;
            await db.SaveChangesAsync();
        }), Task.Run(async () =>
        {
            await using var db = fixture.Context();
            (await db.RestaurantContracts.SingleAsync()).StatusId = 6003;
            await db.SaveChangesAsync();
        }));
        await using var read = fixture.Context();
        Assert.Single(await read.RestaurantDiscoveries.ToListAsync());
    }

    [StockPostgresFact]
    public async Task Support104ReadyPushIsAtomicWithRequestAndSameUuidCannotDuplicateEitherChannel()
    {
        await using var fixture = await FeedbackFixtureAsync();
        var draft = FeedbackDraft() with { Destination = "support", RestaurantId = null };
        await using (var failing = fixture.Context(new FailAudienceEnqueue()))
            await Assert.ThrowsAsync<DbUpdateException>(() => Feedback(failing, pushConfig: AudienceConfig()).CreateAsync(draft, default));
        await using var db = fixture.Context();
        Assert.Empty(await db.FeedbackThreads.ToListAsync());
        Assert.Empty(await db.Notifications.ToListAsync());
        Assert.Empty(await db.AudienceEmailDeliveries.ToListAsync());
        Assert.Empty(await db.OutboxEvents.ToListAsync());
        await Feedback(db, pushConfig: AudienceConfig()).CreateAsync(draft, default);
        await Feedback(db, pushConfig: AudienceConfig()).CreateAsync(draft, default);
        Assert.Single(await db.AudienceEmailDeliveries.ToListAsync());
        var push = Assert.Single(await db.OutboxEvents.Where(row => row.EventType == OutboxEventTypes.MobilePushRequested).ToListAsync());
        Assert.Contains("SupportFeedbackCreated", push.Payload);
        Assert.DoesNotContain("Private", push.Payload);
        Assert.Contains("\"RestaurantId\":null", push.Payload);
    }

    [StockPostgresFact]
    public async Task Support104EmailFailureKeepsOneIntentWithBackoffInsteadOfLosingRequest()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        await Feedback(db).CreateAsync(FeedbackDraft() with { Destination = "support", RestaurantId = null }, default);
        var mail = new Mock<IEmailService>();
        mail.Setup(row => row.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("synthetic-transport-failure"));
        Assert.Equal(0, await AudienceEmails(db, mail.Object).SendAsync(1, default));
        var first = await db.AudienceEmailDeliveries.SingleAsync();
        Assert.Equal(1, first.Attempts);
        Assert.Null(first.CompletedAt);
        Assert.Null(first.LeaseId);
        Assert.True(first.NextAttemptAt > DateTime.UtcNow);
        Assert.Equal(0, await AudienceEmails(db, mail.Object).SendAsync(1, default));
        Assert.Single(await db.FeedbackThreads.ToListAsync());
        Assert.Single(await db.Notifications.ToListAsync());
        mail.Verify(row => row.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [StockPostgresFact]
    public async Task Discovery104CapturesOnlyFirstPublicTransitionRollsBackAndNeverReannounces()
    {
        await using var fixture = await Database.CreateAsync();
        await using (var db = fixture.Context())
        {
            await db.Database.ExecuteSqlRawAsync(RestaurantDiscovery104Sql.InstallSql);
            Assert.Empty(await db.RestaurantDiscoveries.ToListAsync());
            await using (var tx = await db.Database.BeginTransactionAsync())
            {
                db.RestaurantContracts.Add(DiscoveryContract());
                await db.SaveChangesAsync();
                Assert.Single(await db.RestaurantDiscoveries.ToListAsync());
                await tx.RollbackAsync();
            }
            db.ChangeTracker.Clear();
            Assert.Empty(await db.RestaurantDiscoveries.ToListAsync());
            db.RestaurantContracts.Add(DiscoveryContract());
            await db.SaveChangesAsync();
            var first = await db.RestaurantDiscoveries.AsNoTracking().SingleAsync();
            var restaurant = await db.Restaurants.SingleAsync();
            restaurant.IsActive = false;
            await db.SaveChangesAsync();
            restaurant.IsActive = true;
            await db.SaveChangesAsync();
            var again = await db.RestaurantDiscoveries.AsNoTracking().SingleAsync();
            Assert.Equal(first.PublishedAt, again.PublishedAt);
            Assert.Equal(1001, first.AudienceMaxUserId);
            Assert.Empty(await db.Notifications.ToListAsync());
        }
    }

    [StockPostgresFact]
    public async Task Discovery104ExistingPublicBaselineIsSilentAndNewEligibilityStillCaptures()
    {
        await using var fixture = await Database.CreateAsync();
        await using var db = fixture.Context();
        db.RestaurantContracts.Add(DiscoveryContract());
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync(RestaurantDiscovery104Sql.BaselineSql);
        await db.Database.ExecuteSqlRawAsync(RestaurantDiscovery104Sql.InstallSql);
        Assert.NotNull((await db.RestaurantDiscoveries.SingleAsync()).CompletedAt);
        Assert.Equal(0, await DiscoveryProcessor(db).ExpandAsync(100, default));
        Assert.Empty(await db.Notifications.ToListAsync());
    }

    [StockPostgresFact]
    public async Task Discovery104ParallelBatchesAreOncePerActiveCustomerAndFreezeAudience()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using (var db = fixture.Context())
        {
            await db.Database.ExecuteSqlRawAsync(RestaurantDiscovery104Sql.InstallSql);
            var restaurant = await db.Restaurants.SingleAsync(row => row.Id == 1001);
            restaurant.IsActive = false;
            await db.SaveChangesAsync();
            restaurant.IsActive = true;
            await db.SaveChangesAsync();
            (await db.Users.SingleAsync(row => row.Id == 1002)).IsActive = false;
            db.Users.Add(new User { Id = 9999, Name = "Later", Surname = "Private", Email = "later@example.test", Phone = "9999",
                Password = "not-used", IsActive = true, RoleId = 5 });
            await db.SaveChangesAsync();
        }
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            await using var db = fixture.Context(new RealtimeOutboxInterceptor());
            return await DiscoveryProcessor(db).ExpandAsync(1, default);
        }));
        Assert.Equal(1, results.Sum());
        await using var read = fixture.Context();
        var notification = Assert.Single(await read.Notifications.Where(row => row.TypeId == 41).ToListAsync());
        Assert.Equal(1001, notification.UserId);
        Assert.Equal("RestaurantDiscovery", notification.RelatedEntityType);
        Assert.Equal(1001, notification.RelatedEntityId);
        Assert.Single(await read.AudienceEmailDeliveries.ToListAsync());
        Assert.Single(await read.OutboxEvents.Where(row => row.EventType == OutboxEventTypes.MobilePushRequested).ToListAsync());
        Assert.Single(await read.OutboxEvents.Where(row => row.EventType == OutboxEventTypes.NotificationRealtimeRequested).ToListAsync());
        Assert.Equal(0, await DiscoveryProcessor(read).ExpandAsync(100, default));
    }

    [StockPostgresFact]
    public async Task Discovery104FailedFanoutRollsBackInboxEmailPushAndCursor()
    {
        await using var fixture = await Database.CreateAsync();
        await using (var db = fixture.Context())
        {
            await db.Database.ExecuteSqlRawAsync(RestaurantDiscovery104Sql.InstallSql);
            db.RestaurantContracts.Add(DiscoveryContract());
            await db.SaveChangesAsync();
        }
        await using (var failing = fixture.Context(new FailingSave()))
            await Assert.ThrowsAsync<DbUpdateException>(() => DiscoveryProcessor(failing).ExpandAsync(100, default));
        await using var retry = fixture.Context();
        Assert.Empty(await retry.Notifications.ToListAsync());
        Assert.Empty(await retry.AudienceEmailDeliveries.ToListAsync());
        Assert.Empty(await retry.OutboxEvents.ToListAsync());
        Assert.Equal(0, (await retry.RestaurantDiscoveries.SingleAsync()).CursorUserId);
        Assert.Equal(1, await DiscoveryProcessor(retry).ExpandAsync(100, default));
    }

    [StockPostgresFact]
    public async Task Support104OnlyFirstSupportCreateQueuesGenericEmailWithoutChangingOtherEvents()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        var draft = FeedbackDraft() with { Destination = "support", RestaurantId = null };
        var result = await Feedback(db).CreateAsync(draft, default);
        await Feedback(db).CreateAsync(draft, default);
        await Feedback(db, 1005, 1).MessageAsync(new("support"), result.ThreadId, new(Guid.NewGuid(), 1, "Private reply"), default);
        await Feedback(db).MessageAsync(new("customer"), result.ThreadId, new(Guid.NewGuid(), 2, "Private followup"), default);
        await Feedback(db).CreateAsync(FeedbackDraft(), default);
        var delivery = Assert.Single(await db.AudienceEmailDeliveries.Include(row => row.Notification).ToListAsync());
        Assert.Equal(1005, delivery.Notification.UserId);
        Assert.Null(delivery.Notification.RestaurantId);
        Assert.Equal(AudienceNotificationKinds.SupportRequest, delivery.Kind);
        Assert.DoesNotContain("Private", delivery.Notification.Message);
        Assert.DoesNotContain("Private", delivery.Notification.Title);
        Assert.Empty(await db.OutboxEvents.Where(row => row.EventType == OutboxEventTypes.MobilePushRequested).ToListAsync());
    }

    [StockPostgresFact]
    public async Task Support104ParallelEmailWorkersSendOnceAndRevokedAdminIsSuppressed()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using (var db = fixture.Context())
            await Feedback(db).CreateAsync(FeedbackDraft() with { Destination = "support", RestaurantId = null }, default);
        var mail = new Mock<IEmailService>();
        var sent = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            await using var db = fixture.Context();
            return await AudienceEmails(db, mail.Object).SendAsync(1, default);
        }));
        Assert.Equal(1, sent.Sum());
        mail.Verify(row => row.SendAsync("feedback1005@example.test", It.IsAny<string>(),
            It.Is<string>(body => !body.Contains("Private") && body.Contains("/admin/support-requests?threadId=")),
            It.IsAny<CancellationToken>()), Times.Once);
        await using var later = fixture.Context();
        await Feedback(later).CreateAsync(FeedbackDraft() with { Destination = "support", RestaurantId = null }, default);
        (await later.Users.SingleAsync(row => row.Id == 1005)).RoleId = 2;
        await later.SaveChangesAsync();
        Assert.Equal(0, await AudienceEmails(later, mail.Object).SendAsync(10, default));
        Assert.Contains(await later.AudienceEmailDeliveries.ToListAsync(), row => row.ErrorCode == "Suppressed");
    }

    [StockPostgresFact]
    public async Task Discovery104OptOutStillKeepsInboxAndPushButSkipsEmail()
    {
        await using var fixture = await Database.CreateAsync();
        await using var db = fixture.Context();
        await db.Database.ExecuteSqlRawAsync(RestaurantDiscovery104Sql.InstallSql);
        db.RestaurantContracts.Add(DiscoveryContract());
        db.CampaignEmailPreferences.Add(new CampaignEmailPreference { UserId = 1001, EmailEnabled = false, Version = 1 });
        await db.SaveChangesAsync();
        await DiscoveryProcessor(db).ExpandAsync(100, default);
        var mail = new Mock<IEmailService>();
        Assert.Equal(0, await AudienceEmails(db, mail.Object).SendAsync(100, default));
        Assert.Single(await db.Notifications.ToListAsync());
        Assert.Single(await db.OutboxEvents.Where(row => row.EventType == OutboxEventTypes.MobilePushRequested).ToListAsync());
        mail.VerifyNoOtherCalls();
    }

    [StockPostgresFact]
    public async Task Discovery104HiddenRestaurantPausesFanoutAndSuppressesPendingEmail()
    {
        await using var fixture = await Database.CreateAsync();
        await using var db = fixture.Context();
        await db.Database.ExecuteSqlRawAsync(RestaurantDiscovery104Sql.InstallSql);
        db.RestaurantContracts.Add(DiscoveryContract());
        await db.SaveChangesAsync();
        (await db.Restaurants.SingleAsync()).IsActive = false;
        await db.SaveChangesAsync();
        Assert.Equal(0, await DiscoveryProcessor(db).ExpandAsync(100, default));
        Assert.Empty(await db.Notifications.ToListAsync());
        (await db.Restaurants.SingleAsync()).IsActive = true;
        await db.SaveChangesAsync();
        Assert.Equal(1, await DiscoveryProcessor(db).ExpandAsync(100, default));
        (await db.Restaurants.SingleAsync()).IsActive = false;
        await db.SaveChangesAsync();
        var mail = new Mock<IEmailService>();
        Assert.Equal(0, await AudienceEmails(db, mail.Object).SendAsync(100, default));
        mail.VerifyNoOtherCalls();
        Assert.Single(await db.RestaurantDiscoveries.ToListAsync());
        Assert.Single(await db.Notifications.ToListAsync());
        Assert.Equal("Suppressed", (await db.AudienceEmailDeliveries.SingleAsync()).ErrorCode);
    }

    /// <summary>Sintetik aktiv muqavile yaradir; gercek restoran ve provider melumati istifade olunmur.</summary>
    private static RestaurantContract DiscoveryContract() => new()
    {
        RestaurantId = 1001, ContractNumber = "discovery-fixture", StartDate = DateTime.UtcNow.AddDays(-1),
        StatusId = 6003, PaymentPolicyId = 1
    };

    /// <summary>Fanout-u heqiqi repository/DB ve sadece sintetik lokal katalog ile qurur.</summary>
    private static RestaurantDiscoveryProcessor DiscoveryProcessor(ECafeDbContext db)
    {
        var translations = new Mock<ITranslationService>();
        translations.Setup(row => row.GetPublishedAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new TranslationBootstrap().Snapshot);
        var config = AudienceConfig();
        return new(db, new AudienceNotificationWriter(db, new MobilePushOutboxWriter(db, config), config, TimeProvider.System),
            translations.Object, TimeProvider.System);
    }

    /// <summary>Email transportu test mock-udur; trusted loopback origin ve ephemeral token qorunmasi istifade olunur.</summary>
    private static AudienceEmailProcessor AudienceEmails(ECafeDbContext db, IEmailService email)
        => new(db, email, new CampaignEmailPreferences(db, new HttpContextAccessor(), new EphemeralDataProtectionProvider(), TimeProvider.System),
            AudienceConfig(), TimeProvider.System);

    /// <summary>Yalniz sintetik test project ID-si ve loopback linkler verir; real provider ayari yoxdur.</summary>
    private static IConfiguration AudienceConfig() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["MobileApp:PushDeliveryReady"] = "true", ["MobileApp:ExpoProjectId"] = Guid.Empty.ToString(),
        ["Frontend:BaseUrl"] = "http://127.0.0.1:9998"
    }).Build();

}
