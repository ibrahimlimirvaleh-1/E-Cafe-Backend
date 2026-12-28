using System.Net;
using System.Net.Http.Json;
using ECafe.Api.Controllers;
using ECafe.Api.Middlewares;
using ECafe.Api.Security;
using ECafe.Application.Common.Errors;
using ECafe.Application.DTOs.RestaurantReviews;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services.Auth.Concrete;
using ECafe.Application.Services.Monitoring.Abstract;
using ECafe.Application.Services.RestaurantReviews;
using ECafe.Application.Services.RestaurantContract.Abstract;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Redis;
using ECafe.Shared.Http;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;
using static ECafe.Tests.RestaurantReviewFixture;
using static ECafe.Tests.RestaurantReviewTests;

namespace ECafe.Tests;

public sealed class RestaurantReviewHttpTests
{
    private const string Root = "/api/v1/restaurants/8301/reviews";
    private const string Public = "/api/v1/public/restaurants/8301/reviews";

    [Fact]
    public async Task HttpContractHasNoStoreSafePublicProjectionAndScopedCustomerRecovery()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        await using var app = await HostAsync(f); using var client = app.GetTestClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Root + "/me")).StatusCode);
        using var empty = await client.GetAsync(Public); Assert.Equal(HttpStatusCode.OK, empty.StatusCode); Assert.True(empty.Headers.CacheControl!.NoStore);
        Assert.Null((await empty.Content.ReadFromJsonAsync<PublicReviewPage>())!.Summary.Average);
        Authenticate(client, Customer, 5);
        var request = Create(); using var saved = await client.PostAsJsonAsync(Root, request);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var receipt = (await saved.Content.ReadFromJsonAsync<ReviewOperationReceipt>())!;
        Assert.Equal(receipt, await client.GetFromJsonAsync<ReviewOperationReceipt>(Root + "/operations/" + request.RequestId));
        var conflict = await client.PostAsJsonAsync(Root, Create()); Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var body = await client.GetStringAsync(Public);
        foreach (var forbidden in new[] { "PRIVATE_SURNAME", "@example.test", "visitId", "userId", "reservationId", "restricted", "reportedBy" })
            Assert.DoesNotContain(forbidden, body, StringComparison.OrdinalIgnoreCase);
        Authenticate(client, Other, 5);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Root + "/operations/" + request.RequestId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(Root + "/" + receipt.ReviewId, new ReviewEditRequest(Guid.NewGuid(), 1, 1, "Other"))).StatusCode);
    }

    [Fact]
    public async Task HttpManagerReportDoesNotHideAndOnlyVerifiedPlatformAdminCanModerate()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var created = await f.Service.CreateAsync(RestaurantId, Create(), default); f.Db.ChangeTracker.Clear();
        await using var app = await HostAsync(f); using var client = app.GetTestClient();
        Authenticate(client, Manager, 3);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(Root + "/management/" + created.ReviewId + "/reply", new ReviewReplyRequest(Guid.NewGuid(), 0, "Reply"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Root + "/management/" + created.ReviewId + "/report", new ReviewReportRequest(Guid.NewGuid(), "Personal details"))).StatusCode);
        Assert.Single((await client.GetFromJsonAsync<PublicReviewPage>(Public))!.Items);
        var moderation = "/api/v1/platform/restaurant-reviews/8301/8401";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(moderation, new ReviewModerationRequest(Guid.NewGuid(), 1, true, "Wrong role"))).StatusCode);
        Authenticate(client, Admin, 1);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(moderation, new ReviewModerationRequest(Guid.NewGuid(), 1, true, "Personal information"))).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<PublicReviewPage>(Public))!.Items);
        Authenticate(client, Manager, 3);
        Assert.Empty((await client.GetFromJsonAsync<ReviewPage<ManagerReviewView>>(Root + "/management"))!.Items);
        Authenticate(client, Customer, 5);
        Assert.Equal("AwaitingAdminReview", Assert.Single((await client.GetFromJsonAsync<ReviewCustomerContext>(Root + "/me"))!.Visits.Items).Review!.Visibility);
    }

    [Fact]
    public async Task HttpPlatformReviewRoutesKeepExistingMfaRequirement()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        await using var app = await HostAsync(f, false); using var client = app.GetTestClient(); Authenticate(client, Admin, 1);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/platform/restaurant-reviews")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PutAsJsonAsync("/api/v1/platform/restaurant-reviews/8301/8401",
            new ReviewModerationRequest(Guid.NewGuid(), 1, true, "Reason"))).StatusCode);
    }

    [Fact]
    public async Task MissingCreateVersionCannotBeAcceptedAsFirstVisitVersion()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        await using var app = await HostAsync(f); using var client = app.GetTestClient();
        Authenticate(client, Customer, 5);
        using var response = await client.PostAsJsonAsync(Root, new { requestId = Guid.NewGuid(), visitId = VisitId, rating = 4 });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await f.Db.Reviews.ToListAsync());
        Assert.Empty(await f.Db.ReviewOperations.ToListAsync());
    }

    [Theory]
    [InlineData("reactionState")]
    [InlineData("moderationState")]
    public async Task MissingDesiredStateCannotSilentlyDefaultIntoAnOperation(string scenario)
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var created = await f.Service.CreateAsync(RestaurantId, Create(), default);
        f.Actor(Admin);
        await f.Service.ModerateAsync(RestaurantId, VisitId, new(Guid.NewGuid(), 1, true, "Restricted before malformed request"), default);
        f.Db.ChangeTracker.Clear();
        await using var app = await HostAsync(f); using var client = app.GetTestClient();
        HttpResponseMessage response;
        if (scenario == "reactionState")
        {
            f.Actor(Admin);
            await f.Service.ModerateAsync(RestaurantId, VisitId, new(Guid.NewGuid(), 2, false, "Visible for reaction binding"), default);
            f.Db.ChangeTracker.Clear();
            Authenticate(client, Other, 5);
            response = await client.PutAsJsonAsync(Root + "/" + created.ReviewId + "/like", new { requestId = Guid.NewGuid(), expectedVersion = 0 });
        }
        else
        {
            Authenticate(client, Admin, 1);
            response = await client.PutAsJsonAsync("/api/v1/platform/restaurant-reviews/8301/8401",
                new { requestId = Guid.NewGuid(), expectedVersion = 2, reason = "Missing explicit restriction decision" });
        }
        using (response) Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await f.Db.ReviewReactions.ToListAsync());
        f.Db.ChangeTracker.Clear();
        Assert.Equal(scenario != "reactionState", (await f.Db.ReviewVisits.SingleAsync()).IsRestricted);
    }
    /// <summary>Test claim-lərini və seçilmiş profili request header-lərində qurur; canlı credential istifadə etmir.</summary>
    internal static void Authenticate(HttpClient client, int actor, int role)
    {
        client.DefaultRequestHeaders.Clear();
        client.DefaultRequestHeaders.Add("X-Test-Review-User", actor.ToString()); client.DefaultRequestHeaders.Add("X-Test-Review-Role", role.ToString());
        client.DefaultRequestHeaders.Add(RequestHeaderNames.ActiveRoleId, role.ToString());
        client.DefaultRequestHeaders.Add(RequestHeaderNames.ActiveRestaurantId, RestaurantId.ToString());
    }

    /// <summary>İstehsal controller/auth/MFA/error middleware-lərini real scoped servis və sintetik yaddaş DB-si ilə birləşdirir.</summary>
    internal static async Task<WebApplication> HostAsync(RestaurantReviewFixture f, bool verified = true,
        Action<IServiceCollection>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing", ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.UseTestServer(); builder.Logging.ClearProviders(); builder.Services.AddHttpContextAccessor();
        builder.Services.AddControllers().AddApplicationPart(typeof(PublicRestaurantReviewController).Assembly);
        builder.Services.AddSingleton<IErrorMessageProvider>(new ErrorMessageProvider()); builder.Services.AddSingleton(Mock.Of<ICriticalEventReporter>());
        builder.Services.AddSingleton((DbContextOptions<ECafeDbContext>)f.Db.GetService<IDbContextOptions>());
        builder.Services.AddScoped<ECafeDbContext>();
        builder.Services.AddAuthentication("review-test").AddScheme<AuthenticationSchemeOptions, RestaurantReviewTestAuthentication>("review-test", _ => { });
        builder.Services.AddAuthorization(); builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
        builder.Services.AddScoped<IAuthorizationHandler, ActiveRestaurantContractAuthorizationHandler>();
        builder.Services.AddScoped<IPermissionCacheService>(sp => new PermissionCacheService(new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())),
            sp.GetRequiredService<ECafeDbContext>(), NullLogger<PermissionCacheService>.Instance));
        var assignments = new Mock<IUserRestaurantAccessCache>();
        assignments.Setup(row => row.GetActiveRoleIdAsync(It.IsAny<int>(), It.IsAny<int>())).Returns((int user, int restaurant) =>
            f.Db.UserRestaurants.AsNoTracking().Where(row => row.UserId == user && row.RestaurantId == restaurant && row.IsActive)
                .Select(row => (int?)row.RoleId).SingleOrDefaultAsync());
        builder.Services.AddSingleton(assignments.Object);
        var contracts = new Mock<IRestaurantContractService>();
        contracts.Setup(row => row.EnsureRestaurantHasActiveContractAsync(It.IsAny<int>())).Returns(async (int restaurant) =>
        {
            if (!await f.Db.Restaurants.AsNoTracking().AnyAsync(row => row.Id == restaurant && row.IsActive &&
                row.Contracts.Any(contract => contract.StatusId == StatusIds.Contract(ContractStatus.Active))))
                throw new BusinessRuleException(ErrorCode.RestaurantActiveContractRequired);
        });
        builder.Services.AddSingleton(contracts.Object);
        var mfa = new Mock<IMfaService>(); mfa.Setup(row => row.IsSessionVerifiedAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(verified);
        builder.Services.AddSingleton(mfa.Object); builder.Services.AddSingleton<IOptions<MfaOptions>>(Options.Create(new MfaOptions { RequireForSuperAdmins = true }));
        builder.Services.AddScoped<IRestaurantReviewService>(sp => CreateService(sp.GetRequiredService<ECafeDbContext>(), sp.GetRequiredService<IHttpContextAccessor>()));
        configure?.Invoke(builder.Services);
        builder.Services.AddEcafeRateLimiting(builder.Configuration);
        var app = builder.Build(); app.UseMiddleware<ExceptionHandlingMiddleware>(); app.UseRouting(); app.UseAuthentication(); app.UseRateLimiter();
        app.UseMiddleware<AdminMfaMiddleware>(); app.UseAuthorization(); app.MapControllers(); await app.StartAsync(); return app;
    }
}
