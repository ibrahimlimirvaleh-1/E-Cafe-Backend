using System.Net;
using System.Net.Http.Json;
using System.Text;
using ECafe.Api.Controllers;
using ECafe.Api.Middlewares;
using ECafe.Api.Security;
using ECafe.Application.Common.Errors;
using ECafe.Application.DTOs.Feedback;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services.Auth.Concrete;
using ECafe.Application.Services.Feedback;
using ECafe.Application.Services.Monitoring.Abstract;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Authorization;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Redis;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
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
    public async Task FeedbackHttpRealMvcDatabaseMfaAndPrivateImageContractPreserveRoleAndTenantBoundaries()
    {
        await using var fixture = await FeedbackFixtureAsync();
        var verified = false;
        await using var app = await FeedbackHostAsync(fixture, () => verified);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/feedback/capabilities")).StatusCode);
        FeedbackHttpActor(client, 1001);
        var caps = (await client.GetFromJsonAsync<FeedbackCapabilities>("/api/v1/feedback/capabilities"))!;
        Assert.True(caps.CanCreate);
        Assert.Equal(20, caps.PageSize);
        Assert.Equal(10 * 1024 * 1024, caps.Image!.MaximumBytes);
        var restaurants = (await client.GetFromJsonAsync<FeedbackRestaurantPage>("/api/v1/feedback/restaurants"))!;
        Assert.Equal(new[] { 1001, 2002 }, restaurants.Items.Select(row => row.Id));
        using var saved = await client.PostAsJsonAsync("/api/v1/feedback", FeedbackDraft());
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.True(saved.Headers.CacheControl!.NoStore);
        var receipt = (await saved.Content.ReadFromJsonAsync<FeedbackOperationReceipt>())!;
        var customer = $"/api/v1/feedback/{receipt.ThreadId}";
        Assert.Equal(receipt, await client.GetFromJsonAsync<FeedbackOperationReceipt>("/api/v1/feedback/operations/" + receipt.RequestId));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/feedback/operations/" + Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/v1/feedback?unreadOnly=notbool")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/v1/feedback", new StringContent("{}", Encoding.UTF8, "application/json"))).StatusCode);
        FeedbackHttpActor(client, 1002);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(customer)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(customer + "/entries")).StatusCode);
        FeedbackHttpActor(client, 1003, 1001);
        var manager = $"/api/v1/restaurants/1001/feedback/{receipt.ThreadId}";
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(manager)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync(manager + "/read", new FeedbackReadRequest(1))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(manager + "/messages", new FeedbackMessageRequest(Guid.NewGuid(), 1, "Manager reply"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(manager + "/resolve", new FeedbackDecisionRequest(Guid.NewGuid(), 1, "Stale"))).StatusCode);
        FeedbackHttpActor(client, 1006, 1001);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(manager)).StatusCode);
        FeedbackHttpActor(client, 1005);
        const string oversight = "/api/v1/admin/feedback/oversight";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(oversight)).StatusCode);
        verified = true;
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(oversight + "/" + receipt.ThreadId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(oversight + "/" + receipt.ThreadId + "/messages", new FeedbackMessageRequest(Guid.NewGuid(), 2, "No route"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/admin/feedback/support/" + receipt.ThreadId)).StatusCode);
        FeedbackHttpActor(client, 1001);
        int image;
        await using (var db = fixture.Context()) image = await AnnouncementImageAsync(db);
        using var withImage = await client.PostAsJsonAsync(customer + "/messages", new FeedbackMessageRequest(Guid.NewGuid(), 2, "Image", image));
        Assert.Equal(HttpStatusCode.OK, withImage.StatusCode);
        var imageReceipt = (await withImage.Content.ReadFromJsonAsync<FeedbackOperationReceipt>())!;
        using var bytes = await client.GetAsync(customer + $"/entries/{imageReceipt.EntryId}/image");
        Assert.Equal(HttpStatusCode.OK, bytes.StatusCode);
        Assert.Equal("image/png", bytes.Content.Headers.ContentType!.MediaType);
        Assert.True(bytes.Headers.CacheControl!.NoStore && bytes.Headers.CacheControl.Private);
        Assert.Equal("nosniff", Assert.Single(bytes.Headers.GetValues("X-Content-Type-Options")));
    }

    [StockPostgresFact]
    public async Task FeedbackHttpUtf8RequestBoundAndFiniteWriteRateReturnExplicitErrorsWithoutApplyingExtraThreads()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var app = await FeedbackHostAsync(fixture, () => true);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        FeedbackHttpActor(client, 1001);
        var tooLarge = FeedbackDraft() with { Body = new string('x', 17000) };
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.PostAsJsonAsync("/api/v1/feedback", tooLarge)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/feedback", FeedbackDraft())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/feedback", FeedbackDraft())).StatusCode);
        using var blocked = await client.PostAsJsonAsync("/api/v1/feedback", FeedbackDraft());
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.True(blocked.Headers.Contains("Retry-After"));
        await using var read = fixture.Context();
        Assert.Equal(2, await read.FeedbackThreads.CountAsync());
    }

    /// <summary>Yalnız loopback ephemeral Kestrel-də real HTTP/MVC, request-size, MFA və permission qatlarını GUID DB-yə bağlayır.</summary>
    private static async Task<WebApplication> FeedbackHostAsync(Database fixture, Func<bool> verified)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing", ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Logging.ClearProviders();
        builder.Configuration["RateLimiting:FeedbackWrite:PermitLimit"] = "3";
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped(_ => fixture.Context());
        builder.Services.AddControllers().AddApplicationPart(typeof(CustomerFeedbackController).Assembly);
        builder.Services.AddSingleton<IErrorMessageProvider>(new ErrorMessageProvider());
        builder.Services.AddSingleton(Mock.Of<ICriticalEventReporter>());
        builder.Services.AddAuthentication("feedback-test").AddScheme<AuthenticationSchemeOptions, FeedbackTestAuthentication>("feedback-test", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
        builder.Services.AddScoped<IPermissionCacheService>(services =>
        {
            var db = services.GetRequiredService<ECafeDbContext>();
            var mock = new Mock<IPermissionCacheService>();
            mock.Setup(value => value.GetPermissionsAsync(It.IsAny<int>())).Returns((int role) =>
                db.RolePermissions.Where(row => row.RoleId == role).Select(row => row.PermissionId).ToListAsync());
            return mock.Object;
        });
        builder.Services.AddScoped<IUserRestaurantAccessCache>(services =>
        {
            var db = services.GetRequiredService<ECafeDbContext>();
            var mock = new Mock<IUserRestaurantAccessCache>();
            mock.Setup(value => value.GetActiveRoleIdAsync(It.IsAny<int>(), It.IsAny<int>())).Returns((int actor, int restaurant) =>
                db.UserRestaurants.Where(row => row.UserId == actor && row.RestaurantId == restaurant && row.IsActive)
                    .Select(row => (int?)row.RoleId).SingleOrDefaultAsync());
            return mock.Object;
        });
        var mfa = new Mock<IMfaService>();
        mfa.Setup(value => value.IsSessionVerifiedAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(verified);
        builder.Services.AddSingleton(mfa.Object);
        builder.Services.AddSingleton<IOptions<MfaOptions>>(Options.Create(new MfaOptions { RequireForSuperAdmins = true }));
        builder.Services.AddScoped<ICustomerFeedbackService>(services => FeedbackForHttp(services.GetRequiredService<ECafeDbContext>(), services.GetRequiredService<IHttpContextAccessor>()));
        builder.Services.AddEcafeRateLimiting(builder.Configuration);
        var app = builder.Build();
        app.UseMiddleware<ExceptionHandlingMiddleware>();
        app.UseRouting();
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseMiddleware<AdminMfaMiddleware>();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        return app;
    }

    /// <summary>Bir HTTP client-də yalnız sintetik actor/profil header-lərini dəyişir; istehsal tokeni yoxdur.</summary>
    private static void FeedbackHttpActor(HttpClient client, int actor, int? restaurant = null)
    {
        client.DefaultRequestHeaders.Clear();
        client.DefaultRequestHeaders.Add("X-Test-Feedback-Actor", actor.ToString());
        if (restaurant.HasValue)
        {
            client.DefaultRequestHeaders.Add("X-Active-Role-Id", "3");
            client.DefaultRequestHeaders.Add("X-Active-Restaurant-Id", restaurant.Value.ToString());
        }
    }
}
