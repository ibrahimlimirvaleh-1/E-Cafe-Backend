using System.Net;
using System.Net.Http.Json;
using ECafe.Api.Controllers;
using ECafe.Api.Middlewares;
using ECafe.Api.Security;
using ECafe.Application.Common.Errors;
using ECafe.Application.DTOs.ProductAnnouncements;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services.Auth.Concrete;
using ECafe.Application.Services.Monitoring.Abstract;
using ECafe.Application.Services.ProductAnnouncements;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Authorization;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Redis;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.ProductAnnouncements;
using ECafe.Infrastructure.Repositories.Restaurant;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Infrastructure.Repositories.UserRestaurant;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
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

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task AnnouncementHttpRealControllersAndPostgresPreserveMfaRoleScopeAndDynamicLinkContract()
    {
        await using var fixture = await Database.CreateAsync();
        await AnnouncementRoleAsync(fixture, RoleCode.SuperAdmin);
        var verified = false;
        await using var app = await AnnouncementHostAsync(fixture, () => verified);
        using var client = app.GetTestClient();
        const string root = "/api/v1/admin/announcements";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(root + "/capabilities")).StatusCode);
        client.DefaultRequestHeaders.Add("X-Test-Announcement-Role", "1");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(root + "/capabilities")).StatusCode);
        verified = true;
        var capabilities = await client.GetFromJsonAsync<AnnouncementCapabilities>(root + "/capabilities");
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, capabilities!.RoleIds);
        Assert.Equal(1001, Assert.Single((await client.GetFromJsonAsync<AnnouncementRestaurantPage>(root + "/restaurants"))!.Items).Id);
        Assert.Equal(1001, (await client.GetFromJsonAsync<AnnouncementRestaurantOption>(root + "/restaurants/1001"))!.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(root + "/restaurants?afterId=abc")).StatusCode);
        var draft = AnnouncementDraft() with { Destination = ProductAnnouncementPolicy.InternalLink, RestaurantId = 1001,
            TargetPath = "/restaurants/1001?name=%C3%A7inar#reviews" };
        foreach (var invalidPath in new[] { "/account?next=https%3a%2f%2fevil.test", "/account\uFEFF", "/\uFEFFaccount",
            "/account%EF%BB%BF", "/account%ef%bb%bf", "/account?tab=x\uFEFF", "/account?tab=%EF%BB%BF", "/account#%EF%BB%BF" })
        {
            using var rejected = await client.PostAsJsonAsync(root, draft with { TargetPath = invalidPath });
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        }
        await using (var rejectedRead = fixture.Context())
            Assert.Equal(1, await rejectedRead.ProductAnnouncements.CountAsync());
        using var created = await client.PostAsJsonAsync(root, draft);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.True(created.Headers.CacheControl?.NoStore);
        var saved = (await created.Content.ReadFromJsonAsync<AdminAnnouncement>())!;
        Assert.Equal(draft.TargetPath, saved.TargetPath);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(root + $"/{saved.Id}/publish", new AnnouncementVersionRequest(1))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(root + $"/{saved.Id}", draft with { ExpectedVersion = 99 })).StatusCode);
        await AnnouncementRoleAsync(fixture, RoleCode.Customer);
        client.DefaultRequestHeaders.Remove("X-Test-Announcement-Role");
        client.DefaultRequestHeaders.Add("X-Test-Announcement-Role", "5");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(root + "/capabilities")).StatusCode);
        using var pending = await client.GetAsync("/api/v1/announcements/pending");
        Assert.Equal(HttpStatusCode.OK, pending.StatusCode);
        Assert.True(pending.Headers.CacheControl?.NoStore);
        var card = Assert.Single((await pending.Content.ReadFromJsonAsync<AnnouncementBatchResponse>())!.Items);
        Assert.Equal(saved.Id, card.Id);
        Assert.Equal(1001, card.RestaurantId);
        Assert.Equal(draft.TargetPath, card.TargetPath);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync($"/api/v1/announcements/{saved.Id}/acknowledge", new AnnouncementAcknowledgeRequest(1))).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<AnnouncementBatchResponse>("/api/v1/announcements/pending"))!.Items);
        foreach (var role in new[] { RoleCode.Owner, RoleCode.Manager, RoleCode.Waiter, RoleCode.Kitchen })
        {
            await AnnouncementRoleAsync(fixture, role);
            client.DefaultRequestHeaders.Remove("X-Test-Announcement-Role");
            client.DefaultRequestHeaders.Add("X-Test-Announcement-Role", ((int)role).ToString());
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(root + "/restaurants")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(root, draft)).StatusCode);
        }
        await AnnouncementRoleAsync(fixture, RoleCode.SuperAdmin);
        await using (var db = fixture.Context())
        {
            db.RolePermissions.Remove(await db.RolePermissions.SingleAsync(value => value.RoleId == 1 && value.PermissionId == (int)PermissionCode.ManageProductAnnouncements));
            await db.SaveChangesAsync();
        }
        client.DefaultRequestHeaders.Remove("X-Test-Announcement-Role");
        client.DefaultRequestHeaders.Add("X-Test-Announcement-Role", "1");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(root + "/capabilities")).StatusCode);
        await using var read = fixture.Context();
        Assert.Equal(2, await read.ProductAnnouncements.CountAsync());
        Assert.Single(await read.ProductAnnouncementReceipts.ToListAsync());
    }

    /// <summary>Real MVC, MFA və permission middleware-lərini təcrid olunmuş PostgreSQL xidmətinə bağlayır; JWT və MFA provayderi sintetikdir.</summary>
    private static async Task<WebApplication> AnnouncementHostAsync(Database fixture, Func<bool> verified,
        ECafe.Application.Services.MinIO.Abstracts.IMinioService? storage = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing", ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped(_ => fixture.Context());
        builder.Services.AddControllers().AddApplicationPart(typeof(AdminProductAnnouncementController).Assembly);
        builder.Services.AddSingleton<IErrorMessageProvider>(new ErrorMessageProvider());
        builder.Services.AddSingleton(Mock.Of<ICriticalEventReporter>());
        builder.Services.AddAuthentication("announcement-test").AddScheme<AuthenticationSchemeOptions, AnnouncementTestAuthentication>("announcement-test", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
        builder.Services.AddScoped<IPermissionCacheService>(services =>
        {
            var db = services.GetRequiredService<ECafeDbContext>();
            var cache = new Mock<IPermissionCacheService>();
            cache.Setup(value => value.GetPermissionsAsync(It.IsAny<int>())).Returns((int role) =>
                db.RolePermissions.Where(value => value.RoleId == role).Select(value => value.PermissionId).ToListAsync());
            return cache.Object;
        });
        builder.Services.AddSingleton(Mock.Of<IUserRestaurantAccessCache>());
        var mfa = new Mock<IMfaService>();
        mfa.Setup(value => value.IsSessionVerifiedAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(verified);
        builder.Services.AddSingleton(mfa.Object);
        builder.Services.AddSingleton<IOptions<MfaOptions>>(Options.Create(new MfaOptions { RequireForSuperAdmins = true }));
        builder.Services.AddScoped<IProductAnnouncementService>(services =>
        {
            var db = services.GetRequiredService<ECafeDbContext>();
            return new ProductAnnouncementManager(new ProductAnnouncementRepository(db), new UserRepository(db), new UserRestaurantRepository(db),
                new UserRefreshTokenRepository(db), new BaseRepository<RolePermission>(db), new BaseRepository<AuditLog>(db),
                new Transactions(db), services.GetRequiredService<IHttpContextAccessor>(), TimeProvider.System, new RestaurantRepository(db),
                new ProductAnnouncementMedia(new ECafe.Infrastructure.Repositories.File.FileRepository(db),
                    new ECafe.Infrastructure.Repositories.FileType.FileTypeRepository(db), storage ?? Mock.Of<ECafe.Application.Services.MinIO.Abstracts.IMinioService>()));
        });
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
