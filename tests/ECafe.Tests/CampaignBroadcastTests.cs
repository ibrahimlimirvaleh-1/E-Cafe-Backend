using System.Globalization;
using System.Security.Claims;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.Common.Outbox;
using ECafe.Application.DTOs.RestaurantCampaigns;
using ECafe.Application.Features.MobileApp;
using ECafe.Application.Services;
using ECafe.Application.Services.Localization;
using ECafe.Application.Services.Localization.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Services;
using ECafe.Infrastructure.Services.Campaigns;
using ECafe.Infrastructure.Services.Realtime;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;
using Xunit;
using static ECafe.Tests.RestaurantCampaignFixture;

namespace ECafe.Tests;

public sealed class CampaignBroadcastTests
{
    [Fact]
    public async Task RegistrationIssuedSessionAlsoCountsAsPriorLoginWithoutRequiringCustomerToStillBeOnline()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        await SeedAudienceAsync(f.Db);
        f.Db.UserRefreshTokens.Add(new UserRefreshToken { UserId = 105, SessionId = "old-registration", TokenHash = "old-hash",
            CreatedAt = DateTime.UtcNow.AddDays(-2), ExpiresAt = DateTime.UtcNow.AddDays(-1), RevokedAt = DateTime.UtcNow.AddDays(-1) });
        await f.Db.SaveChangesAsync();
        var created = await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request(), default);
        await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(1), true, default);
        await Processor(f.Db, Mock.Of<IEmailService>(), TimeProvider.System).ExpandAsync(100, default);
        var audience = await f.Db.CampaignBroadcastRecipients.OrderBy(row => row.UserId).Select(row => row.UserId).ToArrayAsync();
        Assert.Equal([101, 102, 105], audience);
    }

    [Fact]
    public async Task RepublishNotifiesAgainButWithdrawnOldQueueDoesNotResumeAndPublishedEditsDoNotBroadcast()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        await SeedAudienceAsync(f.Db);
        var created = await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request(), default);
        await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(1), true, default);
        var processor = Processor(f.Db, Mock.Of<IEmailService>(), TimeProvider.System);
        await processor.ExpandAsync(1, default);
        await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(2), false, default);
        await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(3), true, default);
        await processor.ExpandAsync(100, default);
        await processor.ExpandAsync(100, default);
        Assert.Equal(3, await f.Db.CampaignBroadcastRecipients.CountAsync());
        Assert.Equal(2, await f.Db.CampaignBroadcastRecipients.CountAsync(row => row.UserId == 101));
        Assert.Single(await f.Db.CampaignBroadcastRecipients.Where(row => row.UserId == 102).ToListAsync());
        await f.Service.UpdateAsync(RestaurantId, created.Id, new(4, "Edited", "Edited body", null), default);
        Assert.Equal(2, await f.Db.CampaignPublications.CountAsync());
    }

    [Fact]
    public async Task PublicationIsCreatedOnlyForRealTransitionsAndKeepsImmutableContent()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        var created = await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request(), default);
        Assert.Empty(await f.Db.CampaignPublications.ToListAsync());
        var published = await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(1), true, default);
        var first = Assert.Single(await f.Db.CampaignPublications.ToListAsync());
        var snapshot = first.SnapshotJson;
        await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(published.Version), true, default);
        var updated = await f.Service.UpdateAsync(RestaurantId, created.Id, new(published.Version, "Changed", "Changed body", null), default);
        Assert.Single(await f.Db.CampaignPublications.ToListAsync());
        Assert.Equal(snapshot, first.SnapshotJson);
        Assert.Equal(first.CampaignVersion, (await f.Db.RestaurantCampaigns.SingleAsync()).PublicationVersion);
        var unpublished = await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(updated.Version), false, default);
        Assert.Null((await f.Db.RestaurantCampaigns.SingleAsync()).PublicationVersion);
        await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(unpublished.Version), true, default);
        Assert.Equal(2, await f.Db.CampaignPublications.CountAsync());
        await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.SetPublishedAsync(RestaurantId, created.Id, new(1), true, default));
        Assert.Equal(2, await f.Db.CampaignPublications.CountAsync());
    }

    [Fact]
    public async Task FanoutIsBoundedResumableAndOnlyPreviouslyLoggedActiveCustomersReceiveAllChannels()
    {
        await using var f = FixtureWithRealtime();
        await f.SeedAsync();
        await SeedAudienceAsync(f.Db);
        var created = await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTranslationTests.Request(), default);
        await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(1), true, default);
        var clock = new CampaignClock(DateTimeOffset.UtcNow);
        var mail = new Mock<IEmailService>();
        var processor = Processor(f.Db, mail.Object, clock);
        Assert.Equal(1, await processor.ExpandAsync(1, default));
        Assert.Equal(1, await processor.ExpandAsync(1, default));
        Assert.Equal(0, await processor.ExpandAsync(1, default));
        Assert.Equal(0, await processor.ExpandAsync(100, default));
        var recipients = await f.Db.CampaignBroadcastRecipients.OrderBy(row => row.UserId).ToListAsync();
        Assert.Equal([101, 102], recipients.Select(row => row.UserId));
        Assert.Equal(2, await f.Db.Notifications.CountAsync());
        Assert.Equal(2, await f.Db.OutboxEvents.CountAsync(row => row.EventType == OutboxEventTypes.MobilePushRequested));
        Assert.Equal(2, await f.Db.OutboxEvents.CountAsync(row => row.EventType == OutboxEventTypes.NotificationRealtimeRequested));
        Assert.Equal(0, await f.Db.OutboxEvents.CountAsync(row => row.EventType == OutboxEventTypes.EmailNotificationRequested));
        Assert.Equal("English title", (await f.Db.Notifications.SingleAsync(row => row.UserId == 102)).Title);
        Assert.Equal(2, await processor.SendEmailsAsync(10, default));
        Assert.Equal(0, await processor.SendEmailsAsync(10, default));
        mail.Verify(row => row.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        Assert.All(await f.Db.CampaignBroadcastRecipients.ToListAsync(), row => Assert.NotNull(row.EmailSentAt));
        Assert.Empty(await f.Db.Orders.ToListAsync());
        Assert.Empty(await f.Db.Payments.ToListAsync());
    }

    [Theory]
    [InlineData("unpublished")]
    [InlineData("restaurant")]
    [InlineData("contract")]
    [InlineData("inactive")]
    [InlineData("optout")]
    public async Task QueuedEmailRechecksLivePublicationAccountAndPreference(string reason)
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        await SeedAudienceAsync(f.Db);
        var created = await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request(), default);
        await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(1), true, default);
        var mail = new Mock<IEmailService>();
        var processor = Processor(f.Db, mail.Object, new CampaignClock(DateTimeOffset.UtcNow));
        await processor.ExpandAsync(100, default);
        if (reason == "unpublished") await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(2), false, default);
        if (reason == "restaurant") (await f.Db.Restaurants.SingleAsync(row => row.Id == RestaurantId)).IsActive = false;
        if (reason == "contract") (await f.Db.RestaurantContracts.SingleAsync(row => row.RestaurantId == RestaurantId)).StatusId = StatusIds.Contract(ContractStatus.Expired);
        if (reason == "inactive") foreach (var user in await f.Db.Users.Where(row => row.RoleId == 5).ToListAsync()) user.IsActive = false;
        if (reason == "optout") foreach (var id in new[] { 101, 102 }) f.Db.CampaignEmailPreferences.Add(new() { UserId = id, EmailEnabled = false });
        await f.Db.SaveChangesAsync();
        Assert.Equal(0, await processor.SendEmailsAsync(10, default));
        mail.Verify(row => row.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.All(await f.Db.CampaignBroadcastRecipients.ToListAsync(), row => Assert.Equal("Suppressed", row.EmailErrorCode));
    }

    [Fact]
    public async Task EmailRetriesAreLimitedAndDoNotStoreProviderSecrets()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        await SeedAudienceAsync(f.Db);
        var created = await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request(), default);
        await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(1), true, default);
        var mail = new Mock<IEmailService>();
        mail.Setup(row => row.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Provider secret example.test token"));
        var clock = new CampaignClock(DateTimeOffset.UtcNow);
        var processor = Processor(f.Db, mail.Object, clock);
        await processor.ExpandAsync(100, default);
        for (var attempt = 0; attempt < 6; attempt++)
        {
            await processor.SendEmailsAsync(10, default);
            clock.UtcNow = clock.UtcNow.AddHours(1);
        }
        mail.Verify(row => row.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(10));
        Assert.All(await f.Db.CampaignBroadcastRecipients.ToListAsync(), row =>
        {
            Assert.Equal(5, row.EmailAttempts);
            Assert.Equal("DeliveryFailed", row.EmailErrorCode);
            Assert.NotNull(row.EmailCompletedAt);
            Assert.Null(row.EmailSentAt);
        });
    }

    [Fact]
    public async Task PreferencesRequireLiveCustomerAndUnsubscribeOnlyDisablesMarketing()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        await SeedAudienceAsync(f.Db);
        var http = CustomerHttp();
        var protection = new EphemeralDataProtectionProvider();
        var service = new CampaignEmailPreferences(f.Db, new HttpContextAccessor { HttpContext = http }, protection, TimeProvider.System);
        Assert.Equal(new(true, 0), await service.GetAsync(default));
        Assert.Equal(new(false, 1), await service.SetAsync(new(false, 0), default));
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.SetAsync(new(true, 0), default));
        Assert.Equal(new(true, 2), await service.SetAsync(new(true, 1), default));
        var unsubscribe = service.CreateUnsubscribeToken(101);
        Assert.DoesNotContain("101", unsubscribe);
        await service.UnsubscribeAsync(unsubscribe, default);
        await service.UnsubscribeAsync(unsubscribe, default);
        Assert.Equal(new(false, 3), await service.GetAsync(default));
        await Assert.ThrowsAsync<BadRequestException>(() => service.UnsubscribeAsync("invalid", default));
        http.Request.Headers[RequestHeaderNames.ActiveRoleId] = "3";
        await Assert.ThrowsAsync<ForbiddenException>(() => service.GetAsync(default));
        http.Request.Headers[RequestHeaderNames.ActiveRoleId] = "5";
        (await f.Db.UserRefreshTokens.SingleAsync(row => row.UserId == 101)).RevokedAt = DateTime.UtcNow;
        await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedException>(() => service.GetAsync(default));
        Assert.Equal(2, await f.Db.UserRefreshTokens.CountAsync());
    }

    [Theory]
    [InlineData("en", "English title", "Base body")]
    [InlineData("ru", "Base title", "Russian body")]
    public async Task DiscoveryIsLocalizedTenantScopedPublishedOnlyAndDoesNotAffectCatalogTotals(string language, string title, string body)
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        await SeedAudienceAsync(f.Db);
        var created = await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTranslationTests.Request(), default);
        await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(1), true, default);
        await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request(), default);
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            var discovery = new CampaignDiscovery(f.Db);
            var result = await discovery.GetAsync([RestaurantId, RestaurantId + 1], default);
            var summary = result[RestaurantId];
            Assert.Equal(1, summary.ActiveCount);
            Assert.Equal(title, summary.Latest!.Title);
            Assert.Equal(body, summary.Latest.Body);
            Assert.False(result.ContainsKey(RestaurantId + 1));
            (await f.Db.Restaurants.SingleAsync(row => row.Id == RestaurantId)).IsActive = false;
            await f.Db.SaveChangesAsync();
            Assert.Empty(await discovery.GetAsync([RestaurantId], default));
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    /// <summary>Hər test üçün həqiqi realtime interceptor-u və yalnız yaddaşdakı təcrid olunmuş DB-ni birləşdirir.</summary>
    private static RestaurantCampaignFixture FixtureWithRealtime() => new(new ECafeDbContext(new DbContextOptionsBuilder<ECafeDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).AddInterceptors(new RealtimeOutboxInterceptor()).Options));

    /// <summary>İki uyğun müştərini staff, qeyri-aktiv, heç girməyən və yayım vaxtından sonra girən hesablardan ayırır.</summary>
    internal static async Task SeedAudienceAsync(ECafeDbContext db)
    {
        if (!await db.Languages.AnyAsync())
            db.Languages.AddRange(new Language { Id = 1, Code = "az", Name = "AZ", IsActive = true },
                new Language { Id = 2, Code = "en", Name = "EN", IsActive = true }, new Language { Id = 3, Code = "ru", Name = "RU", IsActive = true });
        for (var id = 101; id <= 106; id++)
        {
            db.Users.Add(new User { Id = id, Name = "Synthetic", Surname = "Customer", Password = "test", Email = $"synthetic-{id}@example.test",
                Phone = "test-" + id, IsActive = id != 104, RoleId = id == 103 ? 3 : 5, SessionVersion = 1, PreferredLanguage = id == 102 ? "en" : "az" });
            if (id != 105) db.LoginAttempts.Add(new LoginAttempt { UserId = id, Email = $"synthetic-{id}@example.test", IsSuccessful = true,
                AttemptedAt = id == 106 ? DateTime.UtcNow.AddDays(1) : DateTime.UtcNow.AddDays(-1) });
        }
        db.UserRefreshTokens.Add(new UserRefreshToken { UserId = 101, SessionId = "customer-test", TokenHash = "synthetic-hash",
            ExpiresAt = DateTime.UtcNow.AddDays(1) });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
    }

    /// <summary>SMTP və push providerinə çıxmadan production processor, composer və mövcud push outbox writer-i sınağa bağlayır.</summary>
    internal static CampaignBroadcastProcessor Processor(ECafeDbContext db, IEmailService email, TimeProvider clock)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Frontend:BaseUrl"] = "https://example.test", ["MobileApp:PushDeliveryReady"] = "true", ["MobileApp:ExpoProjectId"] = Guid.Empty.ToString()
        }).Build();
        var translations = new Mock<ITranslationService>();
        translations.Setup(row => row.GetPublishedAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new TranslationSnapshot("test",
            new Dictionary<string, TranslationText> { ["campaign.email.view"] = new("Bax", "View", "Посмотреть"),
                ["campaign.email.unsubscribe"] = new("İmtina", "Unsubscribe", "Отписаться") }));
        var preferences = new CampaignEmailPreferences(db, new HttpContextAccessor(), new EphemeralDataProtectionProvider(), clock);
        return new(db, new MobilePushOutboxWriter(db, config), new CampaignEmailComposer(db, config, preferences, translations.Object), email, clock);
    }

    /// <summary>Yalnız sintetik müştəri və canlı test sessiyasının claim-lərini qurur.</summary>
    internal static DefaultHttpContext CustomerHttp()
    {
        var http = new DefaultHttpContext { User = new(new ClaimsIdentity([new(AuthenticationClaimTypes.UserId, "101"),
            new(ClaimTypes.Role, "5"), new(AuthenticationClaimTypes.SessionVersion, "1"), new(AuthenticationClaimTypes.SessionId, "customer-test")], "test")) };
        http.Request.Headers[RequestHeaderNames.ActiveRoleId] = "5";
        return http;
    }
}
