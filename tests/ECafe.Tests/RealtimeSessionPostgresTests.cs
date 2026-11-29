using System.Security.Claims;
using ECafe.Application.DTOs.Auth;
using ECafe.Application.Services.Auth.Abstract;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;
using Client = ECafe.Tests.RealtimeConnectionHubTests.Client;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task RealLogoutCommitClosesOnlyTheRevokedDeviceWhileRedisIsUnavailable()
    {
        await using var fixture = await Database.CreateAsync();
        var unavailableCache = new Mock<IDistributedCache>();
        unavailableCache.Setup(value => value.RemoveAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("synthetic Redis outage"));
        await using var app = await RealtimeSessionTestHost.StartAsync(() => fixture.Context(), 30, unavailableCache.Object);
        await using var first = await RealtimeSessionRevocationTests.Connect(app, 1001, Session, version: 0);
        await using var tab = await RealtimeSessionRevocationTests.Connect(app, 1001, Session, version: 0);
        await using var other = await RealtimeSessionRevocationTests.Connect(app, 1001, "other-device", version: 0);
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ECafe.Infrastructure.Context.ECafeDbContext>();
            await Service(db, scope.ServiceProvider.GetRequiredService<IUserSessionStateCache>())
                .LogoutSessionAsync(new LogoutRequestDto { RefreshToken = OriginalToken });
        }
        await Task.WhenAll(first.WaitForCloseAsync(), tab.WaitForCloseAsync());
        await RealtimeSessionTestHost.Notifier(app).NotifyNotificationsChangedAsync(1001);
        await other.InvocationAsync();
        await AssertOnlyOtherDeviceActiveAsync(fixture);
    }

    [StockPostgresFact]
    public async Task RealLogoutAllClosesBothDevicesAndOldTokenCannotReconnect()
    {
        await using var fixture = await Database.CreateAsync();
        await using var app = await RealtimeSessionTestHost.StartAsync(() => fixture.Context(), 30);
        await using var first = await RealtimeSessionRevocationTests.Connect(app, 1001, Session, version: 0);
        await using var other = await RealtimeSessionRevocationTests.Connect(app, 1001, "other-device", version: 0);
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ECafe.Infrastructure.Context.ECafeDbContext>();
            var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("userId", "1001")], "test")) };
            await Service(db, scope.ServiceProvider.GetRequiredService<IUserSessionStateCache>(), http).LogoutAllAsync();
        }
        await Task.WhenAll(first.WaitForCloseAsync(), other.WaitForCloseAsync());
        try
        {
            await using var rejected = await Client.ConnectAsync(app, 1001,
                accessToken: RealtimeSessionTestHost.Token(1001, Session, version: 0));
            Assert.False(rejected.Accepted);
        }
        catch (System.Net.WebSockets.WebSocketException) { }
    }

    [StockPostgresFact]
    public async Task RolledBackRevocationDoesNotCloseSocketWhenRevalidationRacesTheTransaction()
    {
        await using var fixture = await Database.CreateAsync();
        await using var app = await RealtimeSessionTestHost.StartAsync(() => fixture.Context());
        await using var client = await RealtimeSessionRevocationTests.Connect(app, 1001, Session, version: 0);
        await using (var db = fixture.Context())
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            (await db.UserRefreshTokens.SingleAsync(token => token.SessionId == Session)).RevokedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await app.Services.GetRequiredService<IUserSessionInvalidationObserver>().RevalidateAsync(1001, Session);
            await transaction.RollbackAsync();
        }
        await app.Services.GetRequiredService<IUserSessionInvalidationObserver>().RevalidateAsync(1001, Session);
        await RealtimeSessionTestHost.Notifier(app).NotifyNotificationsChangedAsync(1001);
        await client.InvocationAsync();
        await using var verify = fixture.Context();
        Assert.Null((await verify.UserRefreshTokens.SingleAsync(token => token.SessionId == Session)).RevokedAt);
    }

    [StockPostgresFact]
    public async Task RealDatabaseRevocationClosesSocketsOnTwoApisWithoutSharedMemoryOrRedis()
    {
        await using var fixture = await Database.CreateAsync();
        await using var firstApi = await RealtimeSessionTestHost.StartAsync(() => fixture.Context());
        await using var secondApi = await RealtimeSessionTestHost.StartAsync(() => fixture.Context());
        await using var first = await RealtimeSessionRevocationTests.Connect(firstApi, 1001, Session, version: 0);
        await using var second = await RealtimeSessionRevocationTests.Connect(secondApi, 1001, Session, version: 0);
        await using var survivor = await RealtimeSessionRevocationTests.Connect(secondApi, 1001, "other-device", version: 0);
        await using (var scope = firstApi.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ECafe.Infrastructure.Context.ECafeDbContext>();
            await Service(db, scope.ServiceProvider.GetRequiredService<IUserSessionStateCache>())
                .LogoutSessionAsync(new LogoutRequestDto { RefreshToken = OriginalToken });
        }
        await Task.WhenAll(first.WaitForCloseAsync(), second.WaitForCloseAsync());
        await RealtimeSessionTestHost.Notifier(secondApi).NotifyNotificationsChangedAsync(1001);
        await survivor.InvocationAsync();
    }

    [StockPostgresFact]
    public async Task SessionManagementRevocationClosesTheSelectedDeviceAfterCommit()
    {
        await using var fixture = await Database.CreateAsync();
        await using var app = await RealtimeSessionTestHost.StartAsync(() => fixture.Context(), 30);
        await using var selected = await RealtimeSessionRevocationTests.Connect(app, 1001, Session, version: 0);
        await using var survivor = await RealtimeSessionRevocationTests.Connect(app, 1001, "other-device", version: 0);
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ECafe.Infrastructure.Context.ECafeDbContext>();
            var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext
            { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("userId", "1001")], "test")) } };
            var service = new ECafe.Application.Services.Auth.Concrete.UserSessionManager(accessor,
                Mock.Of<AutoMapper.IMapper>(), new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(),
                new ECafe.Infrastructure.Repositories.UserRefreshToken.UserRefreshTokenRepository(db),
                scope.ServiceProvider.GetRequiredService<IUserSessionStateCache>(), new Transactions(db));
            await service.RevokeMySessionAsync(Session);
        }
        await selected.WaitForCloseAsync();
        await RealtimeSessionTestHost.Notifier(app).NotifyNotificationsChangedAsync(1001);
        await survivor.InvocationAsync();
    }

    [StockPostgresFact]
    public async Task FailedLogoutTransactionKeepsTheSocketAndDeviceSessionActive()
    {
        await using var fixture = await Database.CreateAsync();
        await using var app = await RealtimeSessionTestHost.StartAsync(() => fixture.Context());
        await using var client = await RealtimeSessionRevocationTests.Connect(app, 1001, Session, version: 0);
        await using (var scope = app.Services.CreateAsyncScope())
        await using (var failing = fixture.Context(new FailingSave()))
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => Service(failing,
                scope.ServiceProvider.GetRequiredService<IUserSessionStateCache>())
                .LogoutSessionAsync(new LogoutRequestDto { RefreshToken = OriginalToken }));
        }
        await app.Services.GetRequiredService<IUserSessionInvalidationObserver>().RevalidateAsync(1001, Session);
        await RealtimeSessionTestHost.Notifier(app).NotifyNotificationsChangedAsync(1001);
        await client.InvocationAsync();
        await using var verify = fixture.Context();
        Assert.Null((await verify.UserRefreshTokens.SingleAsync(token => token.SessionId == Session)).RevokedAt);
    }

    [StockPostgresFact]
    public async Task LastStaffProfileRemovalClosesTheSocketUsingCurrentDatabaseState()
    {
        await using var fixture = await Database.CreateAsync();
        await using (var db = fixture.Context())
        {
            (await db.Users.SingleAsync(user => user.Id == 1001)).RoleId = (int)ECafe.Domain.Enums.RoleCode.Waiter;
            var assignment = await db.UserRestaurants.SingleAsync(value => value.UserId == 1001);
            assignment.RoleId = (int)ECafe.Domain.Enums.RoleCode.Waiter;
            assignment.IsActive = true;
            await db.SaveChangesAsync();
        }
        await using var app = await RealtimeSessionTestHost.StartAsync(() => fixture.Context(), 30);
        await using var client = await RealtimeSessionRevocationTests.Connect(app, 1001, Session, version: 0);
        await using (var db = fixture.Context())
        {
            (await db.UserRestaurants.SingleAsync(value => value.UserId == 1001)).IsActive = false;
            await db.SaveChangesAsync();
        }
        await app.Services.GetRequiredService<IUserSessionInvalidationObserver>().RevalidateAsync(1001);
        await client.WaitForCloseAsync();
    }
}
