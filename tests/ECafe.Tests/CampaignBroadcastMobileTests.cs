using ECafe.Application.Features.MobileApp;
using ECafe.Application.Services;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;
using Xunit;
using static ECafe.Tests.RestaurantCampaignFixture;

namespace ECafe.Tests;

public sealed class CampaignBroadcastMobileTests
{
    [Theory]
    [InlineData("valid", 1)]
    [InlineData("became-staff", 0)]
    [InlineData("revoked", 0)]
    [InlineData("unpublished", 0)]
    [InlineData("inactive-device", 0)]
    [InlineData("foreign-user", 0)]
    [InlineData("foreign-restaurant", 0)]
    [InlineData("missing-recipient", 0)]
    public async Task PushRequiresPublicationMembershipMatchingRestaurantAndCurrentInstallationSession(string variant, int expected)
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        await CampaignBroadcastTests.SeedAudienceAsync(f.Db);
        var created = await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request(), default);
        await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(1), true, default);
        await CampaignBroadcastTests.Processor(f.Db, Mock.Of<IEmailService>(), TimeProvider.System).ExpandAsync(100, default);
        var protection = new EphemeralDataProtectionProvider();
        var project = Guid.Empty;
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MobileApp:PushDeliveryReady"] = "true", ["MobileApp:ExpoProjectId"] = project.ToString()
        }).Build();
        var device = new MobilePushInstallation
        {
            Id = Guid.NewGuid(), UserId = 101, SessionId = "customer-test", ExpoProjectId = project, TokenHash = new string('A', 64),
            ProtectedToken = protection.CreateProtector("ECafe.MobilePush.InstallationToken.v1").Protect("ExpoPushToken[syntheticcampaignfixture]"),
            IsActive = true, RegisteredAt = DateTime.UtcNow
        };
        f.Db.MobilePushInstallations.Add(device);
        var publicationId = (await f.Db.CampaignPublications.SingleAsync()).Id;
        if (variant == "became-staff")
        {
            // Personal profili və canlı sessiya kampaniya üçün müştəri aidiyyətini əvəz etmir.
            (await f.Db.Users.SingleAsync(row => row.Id == 101)).RoleId = (int)RoleCode.Manager;
            f.Db.UserRestaurants.Add(new UserRestaurant { UserId = 101, RestaurantId = RestaurantId, RoleId = (int)RoleCode.Manager, IsActive = true });
            var restaurant = await f.Db.Restaurants.SingleAsync(row => row.Id == RestaurantId);
            restaurant.MobilePushEnabled = true;
            restaurant.ShowMobileDownloadLink = true;
        }
        if (variant == "revoked") (await f.Db.UserRefreshTokens.SingleAsync(row => row.UserId == 101)).RevokedAt = DateTime.UtcNow;
        if (variant == "inactive-device") device.IsActive = false;
        if (variant == "unpublished") await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(2), false, default);
        if (variant == "foreign-user") device.UserId = 103;
        if (variant is "foreign-restaurant" or "missing-recipient")
        {
            f.Db.OutboxEvents.RemoveRange(f.Db.OutboxEvents.Where(row => row.EventType == "MobilePushRequested"));
            new MobilePushOutboxWriter(f.Db, config).Enqueue(new Notification
            {
                UserId = variant == "missing-recipient" ? 105 : 101, RestaurantId = variant == "foreign-restaurant" ? RestaurantId + 1 : RestaurantId,
                ChannelId = (int)NotificationChannel.InApp, RelatedEntityType = "CampaignPublication", RelatedEntityId = publicationId
            });
        }
        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();
        var transport = new Mock<IExpoPushTransport>();
        transport.Setup(row => row.SendLocalizedAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ExpoPushResult(true, "synthetic-ticket", null));
        var processor = new MobilePushDeliveryProcessor(f.Db, config, protection, transport.Object);
        await processor.ExpandOutboxAsync(10, default);
        Assert.Equal(expected, await f.Db.MobilePushDeliveries.CountAsync());
        await processor.SendPendingAsync(10, default);
        transport.Verify(row => row.SendLocalizedAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(expected));
    }
}
