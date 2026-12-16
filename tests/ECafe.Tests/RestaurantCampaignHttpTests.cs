using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using ECafe.Api.Controllers;
using ECafe.Api.Middlewares;
using ECafe.Api.Security;
using ECafe.Application.Common.Errors;
using ECafe.Application.DTOs.RestaurantCampaigns;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services.Monitoring.Abstract;
using ECafe.Application.Services.RestaurantCampaigns;
using ECafe.Application.Services.RestaurantContract.Abstract;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Authorization;
using ECafe.Infrastructure.Redis;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;
using static ECafe.Tests.RestaurantCampaignFixture;

namespace ECafe.Tests;

public sealed class RestaurantCampaignHttpTests
{
    private const string Collection = "/api/v1/restaurants/7101/campaigns";
    private const string PublicCollection = "/api/v1/public/restaurants/7101/campaigns";

    [Theory]
    [InlineData("en", "English title", "Base body")]
    [InlineData("ru", "Base title", "Russian body")]
    public async Task AcceptLanguageLocalizesPublicContentWithoutChangingManagerSource(string language, string title, string body)
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        foreach (var code in new[] { "az", "en", "ru" })
            if (!await f.Db.Languages.AnyAsync(row => row.Code == code))
                f.Db.Languages.Add(new() { Id = ECafe.Domain.Policies.TranslationPolicy.LanguageId(code), Code = code, Name = code });
        await f.Db.SaveChangesAsync();
        await using var app = await HostAsync(f);
        using var client = app.GetTestClient();
        Authenticate(client);
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
        using var creation = await client.PostAsJsonAsync(Collection, RestaurantCampaignTranslationTests.Request());
        Assert.Equal(HttpStatusCode.OK, creation.StatusCode);
        var created = (await creation.Content.ReadFromJsonAsync<ManagerCampaign>())!;
        Assert.Equal("Base title", created.Title);
        Assert.Equal(2, created.Translations!.Count);
        using var publication = await client.PostAsJsonAsync(Collection + $"/{created.Id}/publish", new CampaignVersionRequest(1));
        Assert.Equal(HttpStatusCode.OK, publication.StatusCode);
        using var raw = await client.GetAsync(Collection + $"/{created.Id}");
        Assert.Equal("Base title", (await raw.Content.ReadFromJsonAsync<ManagerCampaign>())!.Title);
        client.DefaultRequestHeaders.Clear();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
        using var response = await client.GetAsync(PublicCollection);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var localized = Assert.Single((await response.Content.ReadFromJsonAsync<PublicCampaignPage>())!.Items);
        Assert.Equal(title, localized.Title);
        Assert.Equal(body, localized.Body);
        Assert.DoesNotContain("translations", await response.Content.ReadAsStringAsync());
        using var foreign = await client.GetAsync(PublicCollection.Replace("7101", "7102"));
        Assert.Empty((await foreign.Content.ReadFromJsonAsync<PublicCampaignPage>())!.Items);
    }

    [Fact]
    public async Task AnonymousReadsAndManagerPublicationUseActualMvcAndDatabaseService()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        await using var app = await HostAsync(f);
        using var client = app.GetTestClient();
        using (var denied = await client.PostAsJsonAsync(Collection, RestaurantCampaignTests.Request()))
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Authenticate(client);
        var request = RestaurantCampaignTests.Request();
        using var createdResponse = await client.PostAsJsonAsync(Collection, request);
        Assert.Equal(HttpStatusCode.OK, createdResponse.StatusCode);
        var created = (await createdResponse.Content.ReadFromJsonAsync<ManagerCampaign>())!;
        using (var replay = await client.PostAsJsonAsync(Collection, request))
            Assert.Equal(created.Id, (await replay.Content.ReadFromJsonAsync<ManagerCampaign>())!.Id);
        using (var conflict = await client.PostAsJsonAsync(Collection, request with { Body = "Other" }))
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        using (var draftPage = await client.GetAsync(PublicCollection))
        {
            Assert.True(draftPage.Headers.CacheControl?.NoStore);
            Assert.Empty((await draftPage.Content.ReadFromJsonAsync<PublicCampaignPage>())!.Items);
        }
        using (var publish = await client.PostAsJsonAsync(Collection + $"/{created.Id}/publish", new CampaignVersionRequest(1)))
        {
            Assert.Equal(HttpStatusCode.OK, publish.StatusCode);
            Assert.Equal(2, (await publish.Content.ReadFromJsonAsync<ManagerCampaign>())!.Version);
        }
        client.DefaultRequestHeaders.Clear();
        using var page = await client.GetAsync(PublicCollection);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var card = Assert.Single((await page.Content.ReadFromJsonAsync<PublicCampaignPage>())!.Items);
        Assert.Equal(created.Id, card.Id);
        Assert.Null(card.ImageUrl);
        var text = await page.Content.ReadAsStringAsync();
        Assert.DoesNotContain("imageFileId", text);
        Assert.DoesNotContain("requestId", text);
        Assert.DoesNotContain("createdBy", text);
        Authenticate(client);
        using (var unpublish = await client.PostAsJsonAsync(Collection + $"/{created.Id}/unpublish", new CampaignVersionRequest(2)))
            Assert.Equal(HttpStatusCode.OK, unpublish.StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<PublicCampaignPage>(PublicCollection))!.Items);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-1")]
    public async Task InvalidPublicCursorIs400(string cursor)
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        await using var app = await HostAsync(f);
        using var client = app.GetTestClient();
        using var response = await client.GetAsync(PublicCollection + "?beforeId=" + cursor);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(2, 7101)]
    [InlineData(3, 7102)]
    public async Task SelectedWrongRoleOrTenantCannotReadOrWrite(int selectedRole, int restaurant)
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        await using var app = await HostAsync(f);
        using var client = app.GetTestClient();
        Authenticate(client, selectedRole, restaurant);
        using var read = await client.GetAsync(Collection);
        using var write = await client.PostAsJsonAsync(Collection, RestaurantCampaignTests.Request());
        Assert.Equal(HttpStatusCode.Forbidden, read.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        Assert.Empty(await f.Db.RestaurantCampaigns.ToListAsync());
    }

    [Fact]
    public async Task OptionalImageEndpointIsAnonymousOnlyWhilePublishedAndNeverCached()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        var fileId = await f.ImageAsync();
        var created = await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request() with { ImageFileId = fileId }, default);
        await using var app = await HostAsync(f);
        using var client = app.GetTestClient();
        var url = PublicCollection + $"/{created.Id}/image";
        using (var hidden = await client.GetAsync(url)) Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(1), true, default);
        using (var image = await client.GetAsync(url))
        {
            Assert.Equal(HttpStatusCode.OK, image.StatusCode);
            Assert.Equal("image/jpeg", image.Content.Headers.ContentType!.MediaType);
            Assert.True(image.Headers.CacheControl?.NoStore);
            Assert.Equal("nosniff", Assert.Single(image.Headers.GetValues("X-Content-Type-Options")));
        }
        await f.Service.SetPublishedAsync(RestaurantId, created.Id, new(2), false, default);
        using var unpublished = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.NotFound, unpublished.StatusCode);
    }

    [Fact]
    public async Task EmptyMalformedAndOversizedFieldsCannotProduceSuccess()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        await using var app = await HostAsync(f);
        using var client = app.GetTestClient();
        Authenticate(client);
        foreach (var body in new object[]
        {
            new { }, new { requestId = "invalid", title = "Title", body = "Body" },
            RestaurantCampaignTests.Request() with { Title = "" },
            RestaurantCampaignTests.Request() with { Body = new string('b', 601) },
            RestaurantCampaignTests.Request() with { RequestId = Guid.Empty },
            RestaurantCampaignTests.Request() with { ImageFileId = -1 }
        })
        {
            using var response = await client.PostAsJsonAsync(Collection, body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        Assert.Empty(await f.Db.RestaurantCampaigns.ToListAsync());
    }

    /// <summary>Test aktorunu yalnız test scheme-i ilə seçir; tətbiqin real JWT təhlükəsizliyini əvəz etmir.</summary>
    private static void Authenticate(HttpClient client, int selectedRole = 3, int restaurant = RestaurantId)
    {
        client.DefaultRequestHeaders.Clear();
        client.DefaultRequestHeaders.Add("X-Test-Campaign-Actor", "manager");
        client.DefaultRequestHeaders.Add(RequestHeaderNames.ActiveRoleId, selectedRole.ToString());
        client.DefaultRequestHeaders.Add(RequestHeaderNames.ActiveRestaurantId, restaurant.ToString());
    }

    /// <summary>İstehsal controller, named authorization handler və xidmətini in-process MVC-də birləşdirir; Redis/storage şəbəkəsi yoxdur.</summary>
    internal static async Task<WebApplication> HostAsync(RestaurantCampaignFixture f)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing", ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        builder.Services.AddScoped<ECafe.Infrastructure.Services.Campaigns.CampaignEmailPreferences>(sp => new(f.Db,
            sp.GetRequiredService<IHttpContextAccessor>(), sp.GetRequiredService<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(), TimeProvider.System));
        builder.Services.AddControllers().AddApplicationPart(typeof(RestaurantCampaignController).Assembly);
        builder.Services.Configure<RequestLocalizationOptions>(options =>
        {
            options.SetDefaultCulture("az").AddSupportedCultures("az", "en", "ru").AddSupportedUICultures("az", "en", "ru");
            options.RequestCultureProviders = [new AcceptLanguageHeaderRequestCultureProvider()];
        });
        builder.Services.AddSingleton<IErrorMessageProvider>(new ErrorMessageProvider());
        builder.Services.AddSingleton(Mock.Of<ICriticalEventReporter>());
        builder.Services.AddAuthentication("campaign-test").AddScheme<AuthenticationSchemeOptions, RestaurantCampaignTestAuthentication>("campaign-test", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
        builder.Services.AddScoped<IAuthorizationHandler, ActiveRestaurantContractAuthorizationHandler>();
        var permissions = new Mock<IPermissionCacheService>();
        permissions.Setup(row => row.GetPermissionsAsync(It.IsAny<int>())).Returns((int role) =>
            f.Db.RolePermissions.Where(row => row.RoleId == role).Select(row => row.PermissionId).ToListAsync());
        builder.Services.AddSingleton(permissions.Object);
        var assignments = new Mock<IUserRestaurantAccessCache>();
        assignments.Setup(row => row.GetActiveRoleIdAsync(It.IsAny<int>(), It.IsAny<int>())).Returns((int user, int restaurant) =>
            f.Db.UserRestaurants.Where(row => row.UserId == user && row.RestaurantId == restaurant && row.IsActive).Select(row => (int?)row.RoleId).SingleOrDefaultAsync());
        builder.Services.AddSingleton(assignments.Object);
        var contracts = new Mock<IRestaurantContractService>();
        contracts.Setup(row => row.EnsureRestaurantHasActiveContractAsync(It.IsAny<int>())).Returns(Task.CompletedTask);
        builder.Services.AddSingleton(contracts.Object);
        // Test contract adapter-dən sonra xidmət real DB aktiv restoran/müqaviləni ayrıca məcburi yoxlayır.
        builder.Services.AddScoped<IRestaurantCampaignService>(sp =>
            new RestaurantCampaignFixture(f.Db, requestContext: sp.GetRequiredService<IHttpContextAccessor>()).Service);
        builder.Services.AddEcafeRateLimiting(builder.Configuration);
        var app = builder.Build();
        app.UseRequestLocalization();
        app.UseMiddleware<ExceptionHandlingMiddleware>();
        app.UseRouting();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        return app;
    }

}
