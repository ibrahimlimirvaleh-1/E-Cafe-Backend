using System.Net;
using System.Net.Http.Json;
using ECafe.Api.Controllers;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Auth;
using ECafe.Application.Features.Commands.Auth.Login;
using ECafe.Application.Features.Commands.Auth.Refresh;
using MediatR;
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

public sealed class BrowserAuthOriginTests
{
    [Theory]
    [InlineData("https://app.example.test")]
    [InlineData("https://admin.example.test")]
    [InlineData("https://APP.EXAMPLE.TEST:443")]
    public async Task TrustedBrowserLoginReachesHandlerAndSetsProtectedCookie(string origin)
    {
        await using var app = await HostAsync();
        using var client = app.GetTestClient();
        using var request = Login();
        request.Headers.Add("Origin", origin);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cookie = string.Join(";", response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("synthetic-refresh", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("https://app.example.test.attacker.test")]
    [InlineData("https://app.example.test:444")]
    [InlineData("http://app.example.test")]
    [InlineData("https://user@app.example.test")]
    [InlineData("https://app.example.test/path")]
    [InlineData("https://app.example.test?query=value")]
    [InlineData("https://app.example.test#fragment")]
    [InlineData("https://app.example.test, https://attacker.test")]
    public async Task UntrustedOrMissingOriginCannotIssueOrRotateCookie(string? origin)
    {
        var mediator = Mediator();
        await using var app = await HostAsync(mediator: mediator);
        using var client = app.GetTestClient();
        foreach (var path in new[] { "/api/v1/user/login", "/api/v1/user/refresh", "/api/v1/user/logout" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path)
                { Content = JsonContent.Create(new { email = "test@example.test", password = "synthetic-password" }) };
            request.Headers.Add("Cookie", "ecafe_refresh_token=synthetic-refresh");
            if (origin is not null) request.Headers.TryAddWithoutValidation("Origin", origin);
            // Etibarsız Origin olduqda düzgün Referer onun yerinə qəbul edilməməlidir.
            if (origin is not null) request.Headers.Add("Referer", "https://app.example.test/profile");
            request.Headers.Add("X-Forwarded-Host", "app.example.test");
            request.Headers.Host = "app.example.test";
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.False(response.Headers.Contains("Set-Cookie"));
        }
        mediator.Verify(x => x.Send(It.IsAny<LoginUserCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        mediator.Verify(x => x.Send(It.IsAny<RefreshTokenCommand>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("https://app.example.test/profile?tab=security", true)]
    [InlineData("https://app.example.test.attacker.test/profile", false)]
    [InlineData("https://user@app.example.test/profile", false)]
    public async Task RefererFallbackUsesExactOrigin(string referer, bool allowed)
    {
        await using var app = await HostAsync();
        using var client = app.GetTestClient();
        using var request = Login();
        request.Headers.Add("Referer", referer);
        using var response = await client.SendAsync(request);
        Assert.Equal(allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task TrustedEmptyBodyRefreshStillUsesHttpOnlyCookie()
    {
        var mediator = Mediator();
        await using var app = await HostAsync(mediator: mediator);
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/user/refresh");
        request.Headers.Add("Origin", "https://app.example.test");
        request.Headers.Add("Cookie", "ecafe_refresh_token=synthetic-refresh");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        mediator.Verify(x => x.Send(It.Is<RefreshTokenCommand>(command => command.RefreshToken == "synthetic-refresh"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task NativeLoginDoesNotRequireBrowserHeadersOrSetWebCookie()
    {
        await using var app = await HostAsync();
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri("https://localhost");
        using var request = Login("/api/v1/mobile/auth/login");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Contains("synthetic-refresh", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("Production", false)]
    [InlineData("Development", true)]
    [InlineData("Local", true)]
    public async Task PlainHttpOriginIsOnlyAcceptedInLocalDevelopment(string environment, bool allowed)
    {
        await using var app = await HostAsync(environment, "http://localhost:8081");
        using var client = app.GetTestClient();
        using var request = Login();
        request.Headers.Add("Origin", "http://localhost:8081");
        using var response = await client.SendAsync(request);
        Assert.Equal(allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task MissingTrustedConfigurationFailsClosed()
    {
        await using var app = await HostAsync(origin: "*");
        using var client = app.GetTestClient();
        using var request = Login();
        request.Headers.Add("Origin", "https://app.example.test");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task CrossOriginFormRegistrationIsRejectedBeforeBindingOrHandling()
    {
        var mediator = Mediator();
        await using var app = await HostAsync(mediator: mediator);
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/user/register")
            { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["email"] = "test@example.test" }) };
        request.Headers.Add("Origin", "https://attacker.test");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        mediator.VerifyNoOtherCalls();
    }

    /// <summary>Yalnız sintetik parolla web/native giriş sorğusu qurur; real hesab məlumatı yoxdur.</summary>
    private static HttpRequestMessage Login(string path = "/api/v1/user/login")
        => new(HttpMethod.Post, path) { Content = JsonContent.Create(new { email = "test@example.test", password = "synthetic-password" }) };

    /// <summary>Auth biznes qatını saxta cavabla əvəz edir; DB, Redis və xarici servis çağırılmır.</summary>
    private static Mock<IMediator> Mediator()
    {
        var mediator = new Mock<IMediator>();
        var response = new AuthResponseDto { AccessToken = "synthetic-access", RefreshToken = "synthetic-refresh" };
        mediator.Setup(x => x.Send(It.IsAny<LoginUserCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(response);
        mediator.Setup(x => x.Send(It.IsAny<RefreshTokenCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(response);
        return mediator;
    }

    /// <summary>Real controller/filter zəncirini yaddaşdaxili HTTP serverdə qurur; canlı şəbəkəyə çıxmır.</summary>
    private static async Task<WebApplication> HostAsync(string environment = "Production",
        string origin = "https://app.example.test", Mock<IMediator>? mediator = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Cors:AllowedOrigins:0"] = origin,
            ["Frontend:BaseUrl"] = origin == "https://app.example.test" ? "https://admin.example.test" : origin
        });
        builder.Services.AddControllers().AddApplicationPart(typeof(AuthController).Assembly);
        builder.Services.AddSingleton((mediator ?? Mediator()).Object);
        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            // Test yalnız filterin rədd cavabını xəritələyir; production exception middleware ayrıca testlərlə örtülüb.
            try { await next(context); }
            catch (ForbiddenException) { context.Response.StatusCode = StatusCodes.Status403Forbidden; }
        });
        app.MapControllers();
        await app.StartAsync();
        return app;
    }
}
