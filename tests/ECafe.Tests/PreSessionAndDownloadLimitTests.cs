using System.Net;
using System.Security.Claims;
using ECafe.Api.Middlewares;
using ECafe.Api.Security;
using ECafe.Application.Common.Errors;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Domain.Exceptions;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class PreSessionAndDownloadLimitTests
{
    [Fact]
    public async Task RejectedPublicRequestsDoNotCallSessionStoreButAnotherWifiUserCanRead()
    {
        var state = NewSessionStore();
        await using var app = BuildHost(state.Object);
        app.MapGet("/catalog", () => "read").RequireRateLimiting(RateLimitPolicyNames.PublicRead);
        await app.StartAsync();
        using var client = app.GetTestClient();

        Assert.Equal(HttpStatusCode.OK, await GetAsync(client, "/catalog", "1"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await GetAsync(client, "/catalog", "1"));
        Assert.Equal(HttpStatusCode.OK, await GetAsync(client, "/catalog", "2"));
        state.Verify(x => x.GetAsync(1), Times.Once);
        state.Verify(x => x.GetAsync(2), Times.Once);
    }

    [Fact]
    public async Task ExcludedPolicyStillUsesOriginalSessionThenRateLimitOrder()
    {
        var state = NewSessionStore();
        await using var app = BuildHost(state.Object);
        app.MapGet("/excluded-test-route", () => "read").RequireRateLimiting(RateLimitPolicyNames.PaymentRead);
        await app.StartAsync();
        using var client = app.GetTestClient();

        Assert.Equal(HttpStatusCode.OK, await GetAsync(client, "/excluded-test-route", "1"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await GetAsync(client, "/excluded-test-route", "1"));
        state.Verify(x => x.GetAsync(1), Times.Exactly(2));
    }

    [Fact]
    public async Task InFlightDownloadBlocksAnotherBufferedDownloadAndReturnsPermitAfterResponse()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var state = NewSessionStore();
        await using var app = BuildHost(state.Object);
        app.MapGet("/view", async (CancellationToken token) =>
        {
            entered.SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            return Results.File(new byte[] { 1 }, "image/png");
        }).RequireRateLimiting(RateLimitPolicyNames.FileDownload);
        app.MapGet("/feedback-image", () => Results.File(new byte[] { 2 }, "image/png"))
            .RequireRateLimiting(RateLimitPolicyNames.FeedbackRead)
            .WithMetadata(new BufferedFileDownloadAttribute());
        app.MapGet("/unrelated", () => "ok").RequireRateLimiting(RateLimitPolicyNames.FeedbackRead);
        await app.StartAsync();
        using var client = app.GetTestClient();

        var held = GetAsync(client, "/view", "1");
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(HttpStatusCode.TooManyRequests, await GetAsync(client, "/feedback-image", "2"));
            state.Verify(x => x.GetAsync(2), Times.Never);
            Assert.Equal(HttpStatusCode.OK, await GetAsync(client, "/unrelated", "2"));
        }
        finally { release.TrySetResult(); }

        Assert.Equal(HttpStatusCode.OK, await held);
        Assert.Equal(HttpStatusCode.OK, await GetAsync(client, "/feedback-image", "2"));
    }

    [Fact]
    public async Task WaitingDownloadAcquiresReleasedPermitBeforeCheckingSession()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var state = NewSessionStore();
        await using var app = BuildHost(state.Object, queueSize: 1);
        app.MapGet("/slow-download", async (CancellationToken token) =>
        {
            entered.SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            return Results.File(new byte[] { 1 }, "image/png");
        }).RequireRateLimiting(RateLimitPolicyNames.FileDownload);
        app.MapGet("/file", () => Results.File(new byte[] { 2 }, "image/png"))
            .RequireRateLimiting(RateLimitPolicyNames.FileDownload);
        await app.StartAsync();
        using var client = app.GetTestClient();

        var held = GetAsync(client, "/slow-download", "1");
        Task<HttpStatusCode> queued;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            queued = GetAsync(client, "/file", "2");
            await Assert.ThrowsAsync<TimeoutException>(() => queued.WaitAsync(TimeSpan.FromMilliseconds(150)));
            state.Verify(x => x.GetAsync(2), Times.Never);
        }
        finally { release.TrySetResult(); }

        Assert.Equal(HttpStatusCode.OK, await held);
        Assert.Equal(HttpStatusCode.OK, await queued);
        state.Verify(x => x.GetAsync(2), Times.Once);
    }

    /// <summary>Yalnız test hesabını qurur və canlı sessiya yoxlaması zəncirinə daxil olan çağırışları müşahidə edir.</summary>
    private static Mock<IUserSessionStateCache> NewSessionStore()
    {
        var state = new Mock<IUserSessionStateCache>();
        state.Setup(value => value.GetAsync(It.IsAny<int>())).ReturnsAsync(new UserSessionState(true, 1));
        return state;
    }

    /// <summary>Canlı şəbəkəyə çıxmadan API route metadata-sı və sessiya middleware-i ilə sınaq hostu qurur.</summary>
    private static WebApplication BuildHost(IUserSessionStateCache state, int queueSize = 0)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RateLimiting:PublicRead:PermitLimit"] = "1",
            ["RateLimiting:PublicRead:AggregateIpPermitLimit"] = "5",
            ["RateLimiting:FileDownload:MaxConcurrentRequests"] = "1",
            ["RateLimiting:FileDownload:MaxQueuedRequests"] = queueSize.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["RateLimiting:PaymentRead:PermitLimit"] = "1"
        });
        builder.Services.AddEcafeRateLimiting(builder.Configuration);
        builder.Services.AddSingleton<IErrorMessageProvider>(new ErrorMessageProvider());
        builder.Services.AddSingleton(state);

        var app = builder.Build();
        app.UseRouting();
        app.Use(async (context, next) =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Loopback;
            context.User = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(AuthenticationClaimTypes.UserId, context.Request.Headers["X-Synthetic-User"].ToString()),
                new Claim(AuthenticationClaimTypes.SessionVersion, "1")
            ], "fixture"));
            await next();
        });
        app.UseWhen(RateLimitingServiceCollectionExtensions.ShouldLimitBeforeSession, branch => branch.UseRateLimiter());
        app.UseMiddleware<ActiveUserMiddleware>();
        app.UseWhen(context => !RateLimitingServiceCollectionExtensions.ShouldLimitBeforeSession(context), branch => branch.UseRateLimiter());
        return app;
    }

    /// <summary>Sınaq hostuna bir sintetik istifadəçinin adi sorğusunu göndərir.</summary>
    private static async Task<HttpStatusCode> GetAsync(HttpClient client, string path, string user)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("X-Synthetic-User", user);
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }
}
