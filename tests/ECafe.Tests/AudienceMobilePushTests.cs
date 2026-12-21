using System.Text.Json;
using System.Security.Claims;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.Common.Outbox;
using ECafe.Application.Features.MobileApp;
using ECafe.Application.Services.Notification;
using ECafe.Application.Services.Localization;
using ECafe.Application.Services.Localization.Abstract;
using ECafe.Application.Services.Localization.Concrete;
using ECafe.Application.DTOs.Notification;
using ECafe.Application.Repositories.User;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Services;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class AudienceMobilePushTests
{
    [Theory]
    [InlineData("az")]
    [InlineData("en")]
    [InlineData("ru")]
    public void Discovery104PersistedArgumentsRenderRestaurantAfterReaderChangesLanguage(string language)
    {
        var bootstrap = new TranslationBootstrap();
        var dictionary = bootstrap.Snapshot.ForLanguage(language);
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        http.HttpContext.Items[TextLocalizer.ContextKey] = dictionary;
        var localizer = new TextLocalizer(http, bootstrap);
        var service = new NotificationTextService(Mock.Of<ITranslationService>(), localizer, Mock.Of<IUserRepository>());
        var notification = new Notification
        {
            Title = "AZ stored", Message = "AZ stored", TitleKey = AudienceNotificationKinds.DiscoveryTitleKey,
            MessageKey = AudienceNotificationKinds.DiscoveryMessageKey,
            TranslationArgumentsJson = JsonSerializer.Serialize(new NotificationTextService.Arguments(null,
                new Dictionary<string, object?> { ["restaurant"] = "Synthetic restaurant" }))
        };
        var response = new NotificationResponse();
        service.LocalizeForReader(notification, response);
        Assert.Equal(dictionary.Messages[AudienceNotificationKinds.DiscoveryTitleKey], response.Title);
        Assert.Contains("Synthetic restaurant", response.Message);
        Assert.DoesNotContain("{{", response.Message);
    }

    [Theory]
    [InlineData("valid", 1)]
    [InlineData("manager", 0)]
    [InlineData("inactive-admin", 0)]
    [InlineData("permission-removed", 0)]
    [InlineData("session-revoked", 0)]
    [InlineData("wrong-destination", 0)]
    [InlineData("wrong-user", 0)]
    [InlineData("restaurant-scope", 0)]
    [InlineData("no-notification", 0)]
    [InlineData("missing-thread", 0)]
    [InlineData("wrong-global-kind", 0)]
    [InlineData("late-permission-removed", 0)]
    [InlineData("late-session-revoked", 0)]
    public async Task SupportPush104RequiresCurrentAuthorizedAdminAndOwnNotificationAndSession(string variant, int expected)
    {
        await using var db = new ECafeDbContext(new DbContextOptionsBuilder<ECafeDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await db.Database.EnsureCreatedAsync();
        var protection = new EphemeralDataProtectionProvider();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["MobileApp:PushDeliveryReady"] = "true", ["MobileApp:ExpoProjectId"] = Guid.Empty.ToString() }).Build();
        var user = new User { Id = 9001, Name = "Admin", Surname = "Synthetic", Email = "admin@example.test", Password = "not-used", Phone = "9001",
            IsActive = true, RoleId = 1 };
        db.Users.Add(user);
        db.UserRefreshTokens.Add(new UserRefreshToken { UserId = user.Id, TokenHash = "synthetic", SessionId = "support-admin-session", ExpiresAt = DateTime.UtcNow.AddDays(1) });
        db.FeedbackThreads.Add(new FeedbackThread { Id = 9101, CustomerUserId = 9002, Destination = "support", Status = "new", Version = 1 });
        var notification = new Notification { Id = 9201, UserId = user.Id, TypeId = 40, ChannelId = 1, StatusId = 1,
            Title = "Məxfi müraciət", Message = "Məxfi müraciət üzrə yeni hadisə var.", RelatedEntityType = "FeedbackThread", RelatedEntityId = 9101 };
        db.Notifications.Add(notification);
        db.MobilePushInstallations.Add(new MobilePushInstallation
        {
            Id = Guid.NewGuid(), UserId = user.Id, SessionId = "support-admin-session", ExpoProjectId = Guid.Empty,
            TokenHash = new string('A', 64), ProtectedToken = protection.CreateProtector("ECafe.MobilePush.InstallationToken.v1")
                .Protect("ExpoPushToken[syntheticSupportFixture]"), IsActive = true, RegisteredAt = DateTime.UtcNow
        });
        new AudienceNotificationWriter(db, new MobilePushOutboxWriter(db, config), config, TimeProvider.System).AddSupportRequest(notification);
        if (variant == "manager") user.RoleId = 3;
        if (variant == "inactive-admin") user.IsActive = false;
        if (variant == "permission-removed") db.RolePermissions.RemoveRange(db.RolePermissions.Where(row => row.RoleId == 1 && row.PermissionId == 35));
        if (variant == "session-revoked") db.UserRefreshTokens.Local.Single().RevokedAt = DateTime.UtcNow;
        if (variant == "wrong-destination") db.FeedbackThreads.Local.Single().Destination = "restaurant";
        if (variant == "wrong-user") notification.UserId = 9002;
        if (variant == "no-notification") notification.IsDeleted = true;
        if (variant == "missing-thread") db.FeedbackThreads.Remove(db.FeedbackThreads.Local.Single());
        if (variant is "restaurant-scope" or "wrong-global-kind")
        {
            var item = db.OutboxEvents.Local.Single();
            item.Payload = JsonSerializer.Serialize(new MobilePushOutboxPayload(user.Id, variant == "restaurant-scope" ? 1001 : null,
                variant == "wrong-global-kind" ? "Order" : AudienceNotificationKinds.SupportRequest, 9101));
        }
        await db.SaveChangesAsync();
        var transport = new Mock<IExpoPushTransport>();
        transport.Setup(row => row.SendLocalizedAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ExpoPushResult(true, "synthetic-ticket", null));
        var processor = new MobilePushDeliveryProcessor(db, config, protection, transport.Object);
        await processor.ExpandOutboxAsync(100, default);
        if (variant == "late-permission-removed") db.RolePermissions.RemoveRange(db.RolePermissions.Where(row => row.RoleId == 1 && row.PermissionId == 35));
        if (variant == "late-session-revoked") db.UserRefreshTokens.Local.Single().RevokedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await processor.SendPendingAsync(100, default);
        Assert.Equal(variant.StartsWith("late-", StringComparison.Ordinal) ? 1 : expected, await db.MobilePushDeliveries.CountAsync());
        transport.Verify(row => row.SendLocalizedAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(expected));
        var payload = db.OutboxEvents.Local.Single().Payload;
        Assert.DoesNotContain("Message", payload);
        Assert.DoesNotContain("Image", payload);
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("permission-removed")]
    [InlineData("manager")]
    [InlineData("session-revoked")]
    public async Task Support104AdministratorInstallationRequiresLiveSupportPermissionAndSession(string variant)
    {
        await using var db = new ECafeDbContext(new DbContextOptionsBuilder<ECafeDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await db.Database.EnsureCreatedAsync();
        var session = new string('a', 32);
        db.Users.Add(new User { Id = 9001, Name = "Admin", Surname = "Synthetic", Email = "admin@example.test", Phone = "9001", Password = "unused",
            IsActive = true, RoleId = variant == "manager" ? 3 : 1 });
        db.UserRefreshTokens.Add(new UserRefreshToken { UserId = 9001, TokenHash = "synthetic", SessionId = session,
            ExpiresAt = DateTime.UtcNow.AddDays(1), RevokedAt = variant == "session-revoked" ? DateTime.UtcNow : null });
        if (variant == "permission-removed") db.RolePermissions.RemoveRange(db.RolePermissions.Where(row => row.RoleId == 1 && row.PermissionId == 35));
        await db.SaveChangesAsync();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
            ["MobileApp:PushDeliveryReady"] = "true", ["MobileApp:ExpoProjectId"] = Guid.Empty.ToString() }).Build();
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] {
            new Claim(AuthenticationClaimTypes.UserId, "9001"), new Claim(AuthenticationClaimTypes.SessionId, session) }, "test")) } };
        var service = new MobilePushInstallationService(db, http, config, new EphemeralDataProtectionProvider());
        var request = new RegisterMobilePushInstallationRequest("ExpoPushToken[syntheticSupportAdminToken]", Guid.Empty);
        if (variant == "valid") Assert.True((await service.RegisterAsync(Guid.NewGuid(), request, default)).IsActive);
        else if (variant == "session-revoked") await Assert.ThrowsAsync<UnauthorizedException>(() => service.RegisterAsync(Guid.NewGuid(), request, default));
        else await Assert.ThrowsAsync<ForbiddenException>(() => service.RegisterAsync(Guid.NewGuid(), request, default));
        Assert.Equal(variant == "valid" ? 1 : 0, await db.MobilePushInstallations.CountAsync());
    }

    [Theory]
    [InlineData("valid", 1)]
    [InlineData("became-staff", 0)]
    [InlineData("hidden", 0)]
    [InlineData("no-membership", 0)]
    [InlineData("foreign-restaurant", 0)]
    [InlineData("session-revoked", 0)]
    [InlineData("inactive-device", 0)]
    [InlineData("not-ready", 0)]
    public async Task Discovery104PushRequiresOwnInboxActiveCustomerPublicRestaurantAndDevice(string variant, int expected)
    {
        await using var fixture = new RestaurantCampaignFixture();
        await fixture.SeedAsync();
        await CampaignBroadcastTests.SeedAudienceAsync(fixture.Db);
        var db = fixture.Db;
        var rid = RestaurantCampaignFixture.RestaurantId;
        db.RestaurantDiscoveries.Add(new RestaurantDiscovery { RestaurantId = rid, RestaurantName = "Synthetic", PublishedAt = DateTime.UtcNow, AudienceMaxUserId = 10000 });
        var notification = new Notification { UserId = 101, RestaurantId = rid, TypeId = 41, ChannelId = 1, StatusId = 1,
            Title = "New restaurant", Message = "Public restaurant", RelatedEntityType = AudienceNotificationKinds.RestaurantDiscovery, RelatedEntityId = rid };
        db.Notifications.Add(notification);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
            ["MobileApp:PushDeliveryReady"] = variant == "not-ready" ? "false" : "true", ["MobileApp:ExpoProjectId"] = Guid.Empty.ToString() }).Build();
        var protection = new EphemeralDataProtectionProvider();
        var device = new MobilePushInstallation { Id = Guid.NewGuid(), UserId = 101, SessionId = "customer-test", ExpoProjectId = Guid.Empty,
            TokenHash = new string('B', 64), IsActive = variant != "inactive-device", RegisteredAt = DateTime.UtcNow,
            ProtectedToken = protection.CreateProtector("ECafe.MobilePush.InstallationToken.v1").Protect("ExpoPushToken[syntheticDiscoveryToken]") };
        db.MobilePushInstallations.Add(device);
        new MobilePushOutboxWriter(db, config).Enqueue(notification);
        if (variant == "became-staff") (await db.Users.SingleAsync(row => row.Id == 101)).RoleId = 3;
        if (variant == "hidden") (await db.Restaurants.SingleAsync(row => row.Id == rid)).IsActive = false;
        if (variant == "no-membership") notification.IsDeleted = true;
        if (variant == "foreign-restaurant") notification.RestaurantId = rid + 1;
        if (variant == "session-revoked") (await db.UserRefreshTokens.SingleAsync(row => row.UserId == 101)).RevokedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        var transport = new Mock<IExpoPushTransport>();
        transport.Setup(row => row.SendLocalizedAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ExpoPushResult(true, "synthetic-ticket", null));
        var processor = new MobilePushDeliveryProcessor(db, config, protection, transport.Object);
        await processor.ExpandOutboxAsync(100, default);
        await processor.SendPendingAsync(100, default);
        transport.Verify(row => row.SendLocalizedAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(expected));
    }
}
