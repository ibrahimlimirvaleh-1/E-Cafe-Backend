using System.Net;
using System.Security.Claims;
using ECafe.Api.Security;
using ECafe.Application.Common.Errors;
using ECafe.Shared.Security;
using ECafe.Domain.Exceptions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace ECafe.Tests;

public sealed class PublicReadRateLimitTests
{
    [Fact]
    public async Task SharedWifiCanUseDistinctVerifiedUserBudgetsButCannotBypassAggregateIpBudget()
    {
        await using var app = await HostAsync(2, 4);
        using var client = app.GetTestClient();
        Assert.Equal(HttpStatusCode.OK, await SendAsync(client, "1"));
        Assert.Equal(HttpStatusCode.OK, await SendAsync(client, "1"));
        Assert.Equal(HttpStatusCode.OK, await SendAsync(client, "2"));
        Assert.Equal(HttpStatusCode.OK, await SendAsync(client, "2"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await SendAsync(client, "3"));
    }

    [Fact]
    public async Task UserBudgetIsSharedAcrossRoutesAndIpRotationAndForwardedHeadersDoNotCreateNewIdentity()
    {
        await using var app = await HostAsync(1, 10);
        using var client = app.GetTestClient();
        Assert.Equal(HttpStatusCode.OK, await SendAsync(client, "1"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await SendAsync(client, "1", "127.0.0.2", "/other"));
        Assert.Equal(HttpStatusCode.OK, await SendAsync(client, null));
        Assert.Equal(HttpStatusCode.TooManyRequests, await SendAsync(client, null));
    }

    [Fact]
    public async Task DefaultAggregateRemainsTheOriginalBudgetAndRejectedResponsesHaveRetryAfter()
    {
        await using var app = await HostAsync(1, null);
        using var client = app.GetTestClient();
        Assert.Equal(HttpStatusCode.OK, await SendAsync(client, "1"));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/read");
        request.Headers.Add("X-Test-User", "2");
        request.Headers.Add("X-Forwarded-For", "198.51.100.42");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.True(response.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        Assert.Contains("TooManyRequests", await response.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
    }

    /// <summary>Yalnız test principal-ı və loopback IP qurur; production JWT/header etibar qaydasını dəyişmir.</summary>
    private static async Task<WebApplication> HostAsync(int userLimit, int? aggregate)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RateLimiting:PublicRead:PermitLimit"] = userLimit.ToString(),
            ["RateLimiting:PublicRead:AggregateIpPermitLimit"] = aggregate?.ToString()
        });
        builder.Services.AddEcafeRateLimiting(builder.Configuration);
        builder.Services.AddSingleton<IErrorMessageProvider>(new ErrorMessageProvider());
        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(context.Request.Headers["X-Test-IP"].FirstOrDefault() ?? "127.0.0.1");
            if (context.Request.Headers["X-Test-User"].FirstOrDefault() is { } id)
                context.User = new(new ClaimsIdentity([new(AuthenticationClaimTypes.UserId, id)], "test-only"));
            await next();
        });
        app.UseRouting();
        app.UseRateLimiter();
        app.MapGet("/read", () => "ok").RequireRateLimiting(RateLimitPolicyNames.PublicRead);
        app.MapGet("/other", () => "ok").RequireRateLimiting(RateLimitPolicyNames.PublicRead);
        app.MapGet("/health", () => "ok");
        await app.StartAsync();
        return app;
    }

    /// <summary>Forwarded header-i saxta verərək əsas IP partition-un bundan dəyişmədiyini yoxlayır.</summary>
    private static async Task<HttpStatusCode> SendAsync(HttpClient client, string? user, string ip = "127.0.0.1", string path = "/read")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (user != null) request.Headers.Add("X-Test-User", user);
        request.Headers.Add("X-Test-IP", ip);
        request.Headers.Add("X-Forwarded-For", Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }
}
