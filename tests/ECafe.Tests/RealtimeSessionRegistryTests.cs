using System.Security.Claims;
using ECafe.Api.Realtime.Sessions;
using ECafe.Application.Services.Auth.Abstract;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class RealtimeSessionRegistryTests
{
    [Fact]
    public async Task LateAdmissionReadCannotResurrectConnectionRevokedByConcurrentLogout()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var validator = new Mock<IRealtimeSessionValidator>();
        validator.Setup(value => value.IsActiveAsync(10, 7, "device-a", It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                if (Interlocked.Increment(ref calls) != 1) return Task.FromResult(false);
                entered.TrySetResult();
                return release.Task;
            });
        await using var provider = Provider(validator.Object);
        var registry = provider.GetRequiredService<RealtimeSessionRegistry>();
        using var closed = new CancellationTokenSource();
        var context = Context(closed);
        var admission = registry.RegisterAsync(context.Object);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await registry.RevalidateAsync(10, "device-a");
        release.SetResult(true);
        Assert.False(await admission);
        context.Verify(value => value.Abort(), Times.Once);
        Assert.False(await registry.ValidateAsync("socket-a", CancellationToken.None));
    }

    [Fact]
    public async Task UnrelatedInvalidationDoesNotQueryOrCloseOtherUserOrDevice()
    {
        var validator = new Mock<IRealtimeSessionValidator>();
        validator.Setup(value => value.IsActiveAsync(10, 7, "device-a", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        await using var provider = Provider(validator.Object);
        var registry = provider.GetRequiredService<RealtimeSessionRegistry>();
        using var closed = new CancellationTokenSource();
        var context = Context(closed);
        Assert.True(await registry.RegisterAsync(context.Object));
        await registry.RevalidateAsync(20, "device-a");
        await registry.RevalidateAsync(10, "device-b");
        validator.Verify(value => value.IsActiveAsync(10, 7, "device-a", It.IsAny<CancellationToken>()), Times.Once);
        context.Verify(value => value.Abort(), Times.Never);
        registry.Remove("socket-a");
    }

    [Theory]
    [InlineData("IntervalSeconds", "0")]
    [InlineData("IntervalSeconds", "31")]
    [InlineData("QueryTimeoutSeconds", "0")]
    [InlineData("QueryTimeoutSeconds", "11")]
    public async Task UnsafeSessionValidationConfigurationIsRejected(string key, string value)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { [$"{RealtimeSessionOptions.SectionName}:{key}"] = value }).Build();
        await using var provider = new ServiceCollection().AddLogging().AddRealtimeSessionSecurity(config).BuildServiceProvider();
        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<RealtimeSessionOptions>>().Value);
    }

    [Theory]
    [InlineData("userId", "0")]
    [InlineData("userId", "-1")]
    [InlineData("sessionVersion", "bad")]
    [InlineData("sessionVersion", "")]
    [InlineData("sessionId", "")]
    [InlineData("exp", "9223372036854775807")]
    [InlineData("exp", "-1")]
    public void MalformedSessionIdentityIsRejected(string name, string value)
    {
        using var closed = new CancellationTokenSource();
        var original = Context(closed).Object.User!;
        var claims = original.Claims.Where(claim => claim.Type != name).Append(new Claim(name, value));
        Assert.Null(RealtimeSessionIdentity.Read(new ClaimsPrincipal(new ClaimsIdentity(claims, "test"))));
        Assert.Null(RealtimeSessionIdentity.Read(new ClaimsPrincipal(new ClaimsIdentity(original.Claims))));
    }

    /// <summary>Reyestri arxa plan timer-i başlatmadan real DI scope-ları və idarə edilən validatorla yaradır.</summary>
    private static ServiceProvider Provider(IRealtimeSessionValidator validator)
        => new ServiceCollection().AddLogging().AddSingleton(validator)
            .AddRealtimeSessionSecurity(new ConfigurationBuilder().Build()).BuildServiceProvider();

    /// <summary>JWT-dən çıxarılmış claim-ləri və server abort siqnalını real bağlantı lifetime-i kimi modelləşdirir.</summary>
    private static Mock<HubCallerContext> Context(CancellationTokenSource closed)
    {
        var context = new Mock<HubCallerContext>();
        context.SetupGet(value => value.ConnectionId).Returns("socket-a");
        context.SetupGet(value => value.UserIdentifier).Returns("10");
        context.SetupGet(value => value.ConnectionAborted).Returns(closed.Token);
        context.SetupGet(value => value.User).Returns(new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("userId", "10"), new Claim("sessionVersion", "7"), new Claim("sessionId", "device-a"),
             new Claim("exp", DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds().ToString())], "test")));
        context.Setup(value => value.Abort()).Callback(closed.Cancel);
        return context;
    }
}
