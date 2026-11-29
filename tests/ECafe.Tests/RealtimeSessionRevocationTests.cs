using ECafe.Application.Services.Auth.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Context;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;
using Client = ECafe.Tests.RealtimeConnectionHubTests.Client;

namespace ECafe.Tests;

public sealed class RealtimeSessionRevocationTests
{
    [Fact]
    public async Task DeviceRevocationClosesAllItsTabsButPreservesOtherDeviceAndUser()
    {
        var contexts = await MemoryAsync();
        await using var app = await RealtimeSessionTestHost.StartAsync(contexts, intervalSeconds: 30);
        await using var first = await Connect(app, 10, "device-a");
        await using var tab = await Connect(app, 10, "device-a");
        await using var other = await Connect(app, 10, "device-b");
        await using var foreign = await Connect(app, 20, "device-a");
        await RevokeAsync(contexts, 10, "device-a");
        await using (var scope = app.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<IUserSessionStateCache>().InvalidateSessionAsync(10, "device-a");
        await Task.WhenAll(first.WaitForCloseAsync(), tab.WaitForCloseAsync());
        await RealtimeSessionTestHost.Notifier(app).NotifyNotificationsChangedAsync(10);
        Assert.Equal("NotificationsChanged", (await other.InvocationAsync()).GetProperty("target").GetString());
        await RealtimeSessionTestHost.Notifier(app).NotifyNotificationsChangedAsync(20);
        await foreign.InvocationAsync();
        await AssertDeniedAsync(app, RealtimeSessionTestHost.Token(10, "device-a"));
    }

    [Fact]
    public async Task LogoutAllVersionChangePreservesFreshSessionAndOtherAccount()
    {
        var contexts = await MemoryAsync();
        await using var app = await RealtimeSessionTestHost.StartAsync(contexts, intervalSeconds: 30);
        await using var first = await Connect(app, 10, "device-a");
        await using var second = await Connect(app, 10, "device-b");
        await using var foreign = await Connect(app, 20, "device-a");
        await using (var db = contexts())
        {
            (await db.Users.SingleAsync(user => user.Id == 10)).SessionVersion++;
            db.UserRefreshTokens.Add(Token(10, "fresh-device"));
            await db.SaveChangesAsync();
        }
        await using var fresh = await Connect(app, 10, "fresh-device", version: 8);
        await app.Services.GetRequiredService<IUserSessionInvalidationObserver>().RevalidateAsync(10);
        await Task.WhenAll(first.WaitForCloseAsync(), second.WaitForCloseAsync());
        await RealtimeSessionTestHost.Notifier(app).NotifyNotificationsChangedAsync(10);
        await fresh.InvocationAsync();
        await RealtimeSessionTestHost.Notifier(app).NotifyNotificationsChangedAsync(20);
        await foreign.InvocationAsync();
    }

    [Fact]
    public async Task AnotherApiClosesRevokedSocketWithoutRedisOrLocalInvalidationSignal()
    {
        var contexts = await MemoryAsync();
        await using var firstApi = await RealtimeSessionTestHost.StartAsync(contexts);
        await using var secondApi = await RealtimeSessionTestHost.StartAsync(contexts);
        await using var first = await Connect(firstApi, 10, "device-a");
        await using var second = await Connect(secondApi, 10, "device-a");
        await using var survivor = await Connect(secondApi, 10, "device-b");
        await RevokeAsync(contexts, 10, "device-a");
        await firstApi.Services.GetRequiredService<IUserSessionInvalidationObserver>().RevalidateAsync(10, "device-a");
        await Task.WhenAll(first.WaitForCloseAsync(), second.WaitForCloseAsync());
        await RealtimeSessionTestHost.Notifier(secondApi).NotifyNotificationsChangedAsync(10);
        await survivor.InvocationAsync();
    }

    [Fact]
    public async Task RedisEvictionFailureDoesNotPreventClosingOrRevokeOtherDevices()
    {
        var contexts = await MemoryAsync();
        var cache = new Mock<IDistributedCache>();
        cache.Setup(value => value.RemoveAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("synthetic Redis outage"));
        await using var app = await RealtimeSessionTestHost.StartAsync(contexts, 30, cache.Object);
        await using var first = await Connect(app, 10, "device-a");
        await using var other = await Connect(app, 10, "device-b");
        await RevokeAsync(contexts, 10, "device-a");
        await using (var scope = app.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<IUserSessionStateCache>().InvalidateSessionAsync(10, "device-a");
        await first.WaitForCloseAsync();
        await RealtimeSessionTestHost.Notifier(app).NotifyNotificationsChangedAsync(10);
        await other.InvocationAsync();
        cache.Verify(value => value.RemoveAsync("user-session-active:10:device-a", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("inactive")]
    [InlineData("deleted")]
    [InlineData("staff-profile")]
    [InlineData("expired-session")]
    public async Task DatabaseSecurityChangesCloseAnAlreadyOpenSocket(string change)
    {
        var contexts = await MemoryAsync();
        await using var app = await RealtimeSessionTestHost.StartAsync(contexts);
        await using var client = await Connect(app, 10, "device-a");
        await using (var db = contexts())
        {
            var user = await db.Users.SingleAsync(user => user.Id == 10);
            if (change == "inactive") user.IsActive = false;
            if (change == "deleted") user.IsDeleted = true;
            if (change == "staff-profile") user.RoleId = (int)RoleCode.Waiter;
            if (change == "expired-session")
                (await db.UserRefreshTokens.SingleAsync(token => token.UserId == 10 && token.SessionId == "device-a")).ExpiresAt = DateTime.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
        }
        await client.WaitForCloseAsync();
    }

    [Fact]
    public async Task RefreshRotationKeepsSameSessionConnectedAndNotificationsWorking()
    {
        var contexts = await MemoryAsync();
        await using var app = await RealtimeSessionTestHost.StartAsync(contexts);
        await using var client = await Connect(app, 10, "device-a");
        await using (var db = contexts())
        {
            (await db.UserRefreshTokens.SingleAsync(token => token.UserId == 10 && token.SessionId == "device-a")).RevokedAt = DateTime.UtcNow;
            db.UserRefreshTokens.Add(Token(10, "device-a"));
            await db.SaveChangesAsync();
        }
        await app.Services.GetRequiredService<IUserSessionInvalidationObserver>().RevalidateAsync(10, "device-a");
        await RealtimeSessionTestHost.Notifier(app).NotifyNotificationsChangedAsync(10);
        await client.InvocationAsync();
    }

    [Fact]
    public async Task AbortedAndRejectedConnectionsReleaseTheirConnectionLimitSlots()
    {
        var contexts = await MemoryAsync();
        await using var app = await RealtimeSessionTestHost.StartAsync(contexts, 30, limit: 1);
        await AssertDeniedAsync(app, RealtimeSessionTestHost.Token(10, "missing-device"));
        await using var first = await Connect(app, 10, "device-a");
        await RevokeAsync(contexts, 10, "device-a");
        await app.Services.GetRequiredService<IUserSessionInvalidationObserver>().RevalidateAsync(10, "device-a");
        await first.WaitForCloseAsync();
        await using var other = await Connect(app, 10, "device-b");
        await RealtimeSessionTestHost.Notifier(app).NotifyNotificationsChangedAsync(10);
        await other.InvocationAsync();
    }

    [Fact]
    public async Task ExpiredAccessTokenClosesSocketEvenWhileDeviceSessionRemainsActive()
    {
        var contexts = await MemoryAsync();
        await using var app = await RealtimeSessionTestHost.StartAsync(contexts, intervalSeconds: 30);
        await using var client = await Client.ConnectAsync(app, 10,
            accessToken: RealtimeSessionTestHost.Token(10, "device-a", lifetimeSeconds: 3));
        Assert.True(client.Accepted);
        await client.WaitForCloseAsync();
        await using var refreshed = await Connect(app, 10, "device-a");
        await RealtimeSessionTestHost.Notifier(app).NotifyNotificationsChangedAsync(10);
        await refreshed.InvocationAsync();
    }

    [Fact]
    public async Task MissingSessionOrVersionAndForeignDeviceAreDenied()
    {
        var contexts = await MemoryAsync();
        await using var app = await RealtimeSessionTestHost.StartAsync(contexts);
        await AssertDeniedAsync(app, RealtimeSessionTestHost.Token(10, null));
        await AssertDeniedAsync(app, RealtimeSessionTestHost.Token(10, "device-a", version: 99));
        await AssertDeniedAsync(app, RealtimeSessionTestHost.Token(10, "unknown-device"));
    }

    [Fact]
    public async Task LongPollingTransportAlsoClosesAfterDeviceRevocation()
    {
        var contexts = await MemoryAsync();
        await using var app = await RealtimeSessionTestHost.StartAsync(contexts, 30);
        await using var survivor = await Connect(app, 10, "device-b");
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var http = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(10) };
        var authentication = "access_token=" + Uri.EscapeDataString(RealtimeSessionTestHost.Token(10, "device-a"));
        using var negotiated = await http.PostAsync("/hubs/user-events/negotiate?negotiateVersion=1&" + authentication, null);
        negotiated.EnsureSuccessStatusCode();
        using var data = JsonDocument.Parse(await negotiated.Content.ReadAsStringAsync());
        var path = "/hubs/user-events?id=" + Uri.EscapeDataString(data.RootElement.GetProperty("connectionToken").GetString()!) + "&" + authentication;
        using (var initial = await http.GetAsync(path)) initial.EnsureSuccessStatusCode();
        await RealtimeConnectionHubTests.PostFrameAsync(http, path, "{\"protocol\":\"json\",\"version\":1}");
        Assert.Contains("{}", await http.GetStringAsync(path));
        await RealtimeConnectionHubTests.PostFrameAsync(http, path,
            "{\"type\":1,\"invocationId\":\"probe\",\"target\":\"__connection_probe\",\"arguments\":[]}");
        Assert.Contains("probe", await http.GetStringAsync(path));
        await RevokeAsync(contexts, 10, "device-a");
        await app.Services.GetRequiredService<IUserSessionInvalidationObserver>().RevalidateAsync(10, "device-a");
        using var closed = await http.GetAsync(path);
        Assert.Contains((int)closed.StatusCode, new[] { 200, 204, 404 });
        if ((int)closed.StatusCode == 200)
            Assert.Contains("\"type\":7", await closed.Content.ReadAsStringAsync());
        await RealtimeSessionTestHost.Notifier(app).NotifyNotificationsChangedAsync(10);
        await survivor.InvocationAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DatabaseFailureOrTimeoutClosesConnectionFailClosed(bool hangs)
    {
        var contexts = await MemoryAsync();
        var available = true;
        var validator = new Mock<IRealtimeSessionValidator>();
        validator.Setup(value => value.IsActiveAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(async (int userId, int version, string session, CancellationToken token) =>
            {
                if (available) return true;
                if (hangs) await Task.Delay(Timeout.Infinite, token);
                throw new IOException("synthetic database outage");
            });
        await using var app = await RealtimeSessionTestHost.StartAsync(contexts, 1, validator: validator.Object);
        await using var client = await Connect(app, 10, "device-a");
        available = false;
        await client.WaitForCloseAsync();
    }

    /// <summary>Real WebSocket qəbulunu tamamlayıb yeni sessiya qorumalarının işlədiyini təsdiqləyir.</summary>
    internal static async Task<Client> Connect(WebApplication app, int userId, string sessionId, int version = 7)
    {
        var client = await Client.ConnectAsync(app, userId, accessToken: RealtimeSessionTestHost.Token(userId, sessionId, version));
        Assert.True(client.Accepted);
        return client;
    }

    /// <summary>Hub-un yanlış sessiyanı close mesajı və ya transportun bağlanması ilə rədd etdiyini yoxlayır.</summary>
    private static async Task AssertDeniedAsync(WebApplication app, string token)
    {
        try { await using var client = await Client.ConnectAsync(app, 10, accessToken: token); Assert.False(client.Accepted); }
        catch (System.Net.WebSockets.WebSocketException) { }
    }

    /// <summary>Tək cihazın aktiv tokenlərini dəyişir; bağlantıya müştəri logout göstərişi göndərmir.</summary>
    internal static async Task RevokeAsync(Func<ECafeDbContext> contexts, int userId, string sessionId)
    {
        await using var db = contexts();
        foreach (var token in await db.UserRefreshTokens.Where(token => token.UserId == userId && token.SessionId == sessionId).ToListAsync())
            token.RevokedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    /// <summary>Hər test üçün ayrıca ortaq yaddaş bazasında iki hesab və fərqli cihazlar yaradır.</summary>
    private static async Task<Func<ECafeDbContext>> MemoryAsync()
    {
        var options = new DbContextOptionsBuilder<ECafeDbContext>()
            .UseInMemoryDatabase("realtime-session-" + Guid.NewGuid().ToString("N"), new InMemoryDatabaseRoot()).Options;
        Func<ECafeDbContext> contexts = () => new(options);
        await using var db = contexts();
        foreach (var id in new[] { 10, 20 })
        {
            db.Users.Add(new User { Id = id, Name = "Session", Surname = "Test", Email = $"session{id}@example.test",
                Phone = id.ToString(), Password = "not-a-live-password", IsActive = true, RoleId = (int)RoleCode.Customer, SessionVersion = 7 });
            db.UserRefreshTokens.Add(Token(id, "device-a"));
            db.UserRefreshTokens.Add(Token(id, "device-b"));
        }
        await db.SaveChangesAsync();
        return contexts;
    }

    /// <summary>Yalnız testdə istifadə edilən unikal hash-li aktiv cihaz tokeni yaradır.</summary>
    private static UserRefreshToken Token(int userId, string sessionId)
        => new() { UserId = userId, SessionId = sessionId, TokenHash = Guid.NewGuid().ToString("N"), ExpiresAt = DateTime.UtcNow.AddDays(1) };
}
