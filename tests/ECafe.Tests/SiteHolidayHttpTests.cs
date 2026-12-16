using Microsoft.Extensions.Caching.Memory;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using ECafe.Infrastructure.Redis;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ECafe.Api.Controllers;
using ECafe.Api.Middlewares;
using ECafe.Api.Security;
using ECafe.Application.Common.Errors;
using ECafe.Application.DTOs.SiteAppearance;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services.Auth.Concrete;
using ECafe.Application.Services.Monitoring.Abstract;
using ECafe.Application.Services.SiteAppearance;
using ECafe.Domain.Exceptions;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class SiteHolidayHttpTests
{
    private const string Admin = "/api/v1/platform/appearance/holiday";
    private const string Public = "/api/v1/public/appearance/holiday";

    [Fact]
    public async Task AnonymousPublicProjectionIsSafeAndAdminNeedsAnAuthenticatedVerifiedPlatformAdmin()
    {
        await using var f = new SiteHolidayFixture();
        await f.SeedAsync();
        await using var app = await HostAsync(f);
        using var client = app.GetTestClient();
        using var response = await client.GetAsync(Public);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(new(false, null, 0, "current"), await response.Content.ReadFromJsonAsync<SiteHolidayPublicResponse>());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PutAsJsonAsync(Admin, new { enabled = true, presetKey = "qurban", expectedRevision = 0 })).StatusCode);
        Authenticate(client);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(Admin, new { enabled = true, presetKey = "qurban", expectedRevision = 0 })).StatusCode);
        client.DefaultRequestHeaders.Clear();
        using var visible = await client.GetAsync(Public);
        var text = await visible.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(text);
        Assert.Equal(["enabled", "presetKey", "revision", "freshness"], json.RootElement.EnumerateObject().Select(property => property.Name));
        Assert.Equal("qurban", json.RootElement.GetProperty("presetKey").GetString());
        Assert.DoesNotContain("updatedAt", text);
        Assert.DoesNotContain("updatedBy", text);
        Assert.DoesNotContain("presetKeys", text);
        Assert.DoesNotContain("holiday@example.test", text);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public async Task RoleAttributeAndLiveServiceBothRejectNonPlatformRoles(int role)
    {
        await using var f = new SiteHolidayFixture();
        await f.SeedAsync(role);
        await using var app = await HostAsync(f);
        using var client = app.GetTestClient();
        Authenticate(client, role.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(Admin, new { enabled = false, presetKey = (string?)null, expectedRevision = 0 })).StatusCode);
        Authenticate(client, "1");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Admin)).StatusCode);
        Assert.Empty(await f.Db.SiteHolidaySettings.ToListAsync());
    }

    [Fact]
    public async Task ExistingAdminMfaMiddlewareStillProtectsTheNewBusinessPaths()
    {
        await using var f = new SiteHolidayFixture();
        await f.SeedAsync();
        await using var app = await HostAsync(f, verified: false);
        using var client = app.GetTestClient();
        Authenticate(client);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PutAsJsonAsync(Admin, new { enabled = true, presetKey = "newyear", expectedRevision = 0 })).StatusCode);
        Assert.Empty(await f.Db.SiteHolidaySettings.ToListAsync());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"enabled\":true,\"expectedRevision\":0}")]
    [InlineData("{\"presetKey\":\"newyear\",\"expectedRevision\":0}")]
    [InlineData("{\"enabled\":true,\"presetKey\":\"newyear\"}")]
    [InlineData("{\"enabled\":true,\"presetKey\":null,\"expectedRevision\":0}")]
    [InlineData("{\"enabled\":false,\"presetKey\":\"remote.js\",\"expectedRevision\":0}")]
    [InlineData("{\"enabled\":\"true\",\"presetKey\":\"newyear\",\"expectedRevision\":0}")]
    [InlineData("{\"enabled\":true,\"presetKey\":\"newyear\",\"expectedRevision\":-1}")]
    public async Task MalformedOrUnknownSettingsCannotBeSavedThroughHttp(string body)
    {
        await using var f = new SiteHolidayFixture();
        await f.SeedAsync();
        await using var app = await HostAsync(f);
        using var client = app.GetTestClient();
        Authenticate(client);
        using var response = await client.PutAsync(Admin, new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await f.Db.SiteHolidaySettings.ToListAsync());
    }

    [Fact]
    public async Task VersionedHttpSaveConflictAndReReadDoNotLoseThePersistedSelection()
    {
        await using var f = new SiteHolidayFixture();
        await f.SeedAsync();
        await using var app = await HostAsync(f);
        using var client = app.GetTestClient();
        Authenticate(client);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(Admin, new { enabled = false, presetKey = "novruz", expectedRevision = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(Admin, new { enabled = true, presetKey = "newyear", expectedRevision = 0 })).StatusCode);
        var stored = await client.GetFromJsonAsync<SiteHolidayAdminResponse>(Admin);
        Assert.Equal("novruz", stored!.PresetKey);
        Assert.False(stored.Enabled);
        Assert.Equal(1, stored.Revision);
        Assert.Equal(16, stored.PresetKeys.Count);
        var publicSetting = await client.GetFromJsonAsync<SiteHolidayPublicResponse>(Public);
        Assert.Null(publicSetting!.PresetKey);
        Assert.False(publicSetting.Enabled);
    }

    [Fact]
    public async Task RemovedAppearancePermissionDeniesPreviouslySuccessfulAdminReadAndWriteButNotPublic()
    {
        await using var f = new SiteHolidayFixture();
        await f.SeedAsync();
        await using var app = await HostAsync(f);
        using var client = app.GetTestClient();
        Authenticate(client);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Admin)).StatusCode);
        var grant = await f.Db.RolePermissions.SingleAsync(row => row.RoleId == (int)RoleCode.SuperAdmin && row.PermissionId == (int)PermissionCode.ManageSiteAppearance);
        f.Db.RolePermissions.Remove(grant);
        await f.Db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(Admin, new { enabled = true, presetKey = "qurban", expectedRevision = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Public)).StatusCode);
        Assert.Empty(await f.Db.SiteHolidaySettings.ToListAsync());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public async Task AGrantToAnotherRoleCannotExpandThePlatformAdminAudience(int role)
    {
        await using var f = new SiteHolidayFixture();
        await f.SeedAsync(role);
        f.Db.RolePermissions.Add(new RolePermission { RoleId = role, PermissionId = (int)PermissionCode.ManageSiteAppearance });
        await f.Db.SaveChangesAsync();
        await using var app = await HostAsync(f);
        using var client = app.GetTestClient();
        Authenticate(client, role.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(Admin, new { enabled = true, presetKey = "novruz", expectedRevision = 0 })).StatusCode);
        Assert.Empty(await f.Db.SiteHolidaySettings.ToListAsync());
    }

    /// <summary>Real HTTP auth claim-lərini yalnız test scheme-ində qurur; istehsal JWT, cookie və ya canlı hesaba ehtiyac yoxdur.</summary>
    private static void Authenticate(HttpClient client, string role = "1")
    {
        client.DefaultRequestHeaders.Clear();
        client.DefaultRequestHeaders.Add("X-Test-Holiday-Role", role);
        client.DefaultRequestHeaders.Add(RequestHeaderNames.ActiveRoleId, "1");
    }

    /// <summary>İstehsal controller/MFA middleware və həqiqi persistence xidmətini in-process TestServer-də birləşdirir.</summary>
    private static async Task<WebApplication> HostAsync(SiteHolidayFixture f, bool verified = true)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing", ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddControllers().AddApplicationPart(typeof(SiteAppearanceController).Assembly);
        builder.Services.AddSingleton<IErrorMessageProvider>(new ErrorMessageProvider());
        builder.Services.AddSingleton(Mock.Of<ICriticalEventReporter>());
        builder.Services.AddAuthentication("holiday-test").AddScheme<AuthenticationSchemeOptions, SiteHolidayTestAuthentication>("holiday-test", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
        builder.Services.AddSingleton<IPermissionCacheService>(new PermissionCacheService(
            new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())), f.Db, NullLogger<PermissionCacheService>.Instance));
        builder.Services.AddSingleton(Mock.Of<IUserRestaurantAccessCache>());
        var mfa = new Mock<IMfaService>();
        mfa.Setup(row => row.IsSessionVerifiedAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(verified);
        builder.Services.AddSingleton(mfa.Object);
        builder.Services.AddSingleton<IOptions<MfaOptions>>(Options.Create(new MfaOptions { RequireForSuperAdmins = true }));
        builder.Services.AddScoped<ISiteHolidayService>(sp => f.CreateService(sp.GetRequiredService<IHttpContextAccessor>()));
        builder.Services.AddEcafeRateLimiting(builder.Configuration);
        var app = builder.Build();
        app.UseMiddleware<ExceptionHandlingMiddleware>();
        app.UseRouting();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseMiddleware<AdminMfaMiddleware>();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        return app;
    }
}
