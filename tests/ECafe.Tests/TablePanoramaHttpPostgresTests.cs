using System.Net;
using System.Net.Http.Json;
using System.Text;
using AutoMapper;
using ECafe.Api.Controllers;
using ECafe.Api.Middlewares;
using ECafe.Api.Security;
using ECafe.Application.Common.Errors;
using ECafe.Application.DTOs.File;
using ECafe.Application.DTOs.TablePanorama;
using ECafe.Application.Features.Commands.File;
using ECafe.Application.Mappings;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services.Auth.Concrete;
using ECafe.Application.Services.FileAccess.Concrete;
using ECafe.Application.Services.ImageProcessing.Concrete;
using ECafe.Application.Services.Monitoring.Abstract;
using ECafe.Application.Services.TablePanoramas;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Authorization;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Redis;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.File;
using ECafe.Infrastructure.Repositories.FileType;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Infrastructure.Repositories.UserRestaurant;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task TablePanoramaHttpAdminMfaAndSelectedProfileAreNotBypassedByNewMediaRoutes()
    {
        await using var fixture = await PanoramaFixtureAsync();
        using var images = new ImageProcessingManager(new ConfigurationBuilder().Build());
        var verified = false;
        await using var app = await PanoramaHostAsync(fixture, images, () => verified);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        FeedbackHttpActor(client, 1005);
        const string route = "/api/v1/admin/restaurants/1001/table-panoramas";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(route)).StatusCode);
        verified = true;
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(route)).StatusCode);
        client.DefaultRequestHeaders.Add("X-Active-Role-Id", "3");
        client.DefaultRequestHeaders.Add("X-Active-Restaurant-Id", "1001");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/manager/restaurants/1001/table-panoramas")).StatusCode);
    }

    [StockPostgresFact]
    public async Task TablePanoramaHttpMvcBindingPermissionsPrivateHeadersAndVersionReceiptReadbackAreReal()
    {
        await using var fixture = await PanoramaFixtureAsync();
        using var images = new ImageProcessingManager(new ConfigurationBuilder().Build());
        await using var app = await PanoramaHostAsync(fixture, images);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        const string root = "/api/v1/admin/restaurants/1001/table-panoramas";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(root)).StatusCode);
        var empty = (await client.GetFromJsonAsync<TablePanoramaPublicResponse>("/api/v1/restaurants/1001/table-panoramas"))!;
        Assert.Empty(empty.Items);
        FeedbackHttpActor(client, 1003, 1001);
        var readonlyContext = (await client.GetFromJsonAsync<TablePanoramaContextResponse>("/api/v1/manager/restaurants/1001/table-panoramas"))!;
        Assert.False(readonlyContext.CanManage);
        Assert.Null(readonlyContext.UploadPolicy);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(root + "/setting", new TablePanoramaSettingRequest(Guid.NewGuid(), 1, true))).StatusCode);
        FeedbackHttpActor(client, 1005);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync(root + "/setting", new StringContent("{}", Encoding.UTF8, "application/json"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync(root + "/setting", new StringContent("{\"requestId\":\"bad\",\"expectedVersion\":1,\"enabled\":true}", Encoding.UTF8, "application/json"))).StatusCode);
        var request = new TablePanoramaSettingRequest(Guid.NewGuid(), 1, true);
        using var saved = await client.PutAsJsonAsync(root + "/setting", request);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.True(saved.Headers.CacheControl!.NoStore);
        var receipt = (await saved.Content.ReadFromJsonAsync<TablePanoramaReceipt>())!;
        Assert.Equal(receipt, await client.GetFromJsonAsync<TablePanoramaReceipt>(root + "/operations/" + request.RequestId));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(root + "/setting", request with { Enabled = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(root + "/setting", request with { RequestId = Guid.NewGuid() })).StatusCode);
        using var missing = await client.GetAsync(root + "/operations/" + Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Contains("TablePanoramaRequestNotFound", await missing.Content.ReadAsStringAsync());
        int id;
        await using (var db = fixture.Context()) id = await PanoramaFileAsync(db);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(root + "/4001", new TablePanoramaSaveRequest(Guid.NewGuid(), 0, id))).StatusCode);
        client.DefaultRequestHeaders.Clear();
        var map = (await client.GetFromJsonAsync<TablePanoramaPublicResponse>("/api/v1/restaurants/1001/table-panoramas"))!;
        var item = Assert.Single(map.Items);
        using var media = await client.GetAsync(item.ImageUrl);
        Assert.Equal(HttpStatusCode.OK, media.StatusCode);
        Assert.Equal("image/png", media.Content.Headers.ContentType!.MediaType);
        Assert.True(media.Headers.CacheControl!.NoStore && media.Headers.CacheControl.Private);
        Assert.Equal("nosniff", Assert.Single(media.Headers.GetValues("X-Content-Type-Options")));
        FeedbackHttpActor(client, 1005);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(root + "/setting", new TablePanoramaSettingRequest(Guid.NewGuid(), 2, false))).StatusCode);
        client.DefaultRequestHeaders.Clear();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(item.ImageUrl)).StatusCode);
        FeedbackHttpActor(client, 1003, 1001);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/manager/restaurants/1001/table-panoramas/4001/1/image")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/manager/restaurants/2002/table-panoramas")).StatusCode);
    }

    [StockPostgresFact]
    public async Task TablePanoramaActualUploadHandlerUsesAdminOnlyPrivateTypeAndNativeDecodeWithoutResize()
    {
        await using var fixture = await PanoramaFixtureAsync();
        await using var db = fixture.Context();
        using var images = new ImageProcessingManager(new ConfigurationBuilder().Build());
        var storage = PanoramaStorage();
        UploadGeneratedFileDto? uploaded = null;
        storage.Setup(value => value.UploadFileAsync(It.IsAny<UploadGeneratedFileDto>(), It.IsAny<FileUploadPolicy>()))
            .Callback<UploadGeneratedFileDto, FileUploadPolicy>((dto, _) => uploaded = dto).ReturnsAsync("synthetic-upload-no-provider");
        var http = PanoramaHttp();
        var access = new TablePanoramaAccess(new UserRepository(db), new UserRefreshTokenRepository(db), new UserRestaurantRepository(db),
            new BaseRepository<RolePermission>(db), http, TimeProvider.System);
        var mapper = new MapperConfiguration(config => config.AddProfile<AuthProfile>(), NullLoggerFactory.Instance).CreateMapper();
        var handler = new FileUploadCommandHandler(storage.Object, new FileRepository(db), new FileTypeRepository(db),
            new FileAccessUrlService(storage.Object, new ConfigurationBuilder().Build()), images, http, mapper, access);
        var bytes = TablePanoramaImageTests.Bytes(160, 80);
        using var stream = new MemoryStream(bytes);
        var input = new FormFile(stream, 0, stream.Length, "File", "prepared.png") { Headers = new HeaderDictionary(), ContentType = "image/png" };
        var response = await handler.Handle(new FileUploadCommand { FileTypeId = 9, File = input }, default);
        Assert.Equal(9, response.FileTypeId);
        Assert.False(response.IsPublic || response.IsAttached);
        Assert.DoesNotContain("http", response.Url);
        Assert.NotNull(uploaded);
        using var decoded = new ImageMagick.MagickImage(uploaded.Bytes);
        Assert.Equal(160u, decoded.Width);
        Assert.Equal(80u, decoded.Height);
        storage.Verify(value => value.GenerateFileUrl(It.IsAny<string>()), Times.Never);
        foreach (var (actor, role) in new[] { (1001, 5), (1003, 3), (1006, 2), (1007, 4), (1008, 6) })
        {
            var forbidden = PanoramaHttp(actor, role, 1001);
            var denied = new TablePanoramaAccess(new UserRepository(db), new UserRefreshTokenRepository(db),
                new UserRestaurantRepository(db), new BaseRepository<RolePermission>(db), forbidden, TimeProvider.System);
            var other = new FileUploadCommandHandler(storage.Object, new FileRepository(db), new FileTypeRepository(db),
                new FileAccessUrlService(storage.Object, new ConfigurationBuilder().Build()), images, forbidden, mapper, denied);
            await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.ForbiddenException>(() =>
                other.Handle(new FileUploadCommand { FileTypeId = 9, File = input }, default));
        }
        storage.Verify(value => value.UploadFileAsync(It.IsAny<UploadGeneratedFileDto>(), It.IsAny<FileUploadPolicy>()), Times.Once);
        Assert.Single(await db.Files.Where(row => row.FileTypeId == 9).ToListAsync());
        Assert.Empty(await db.TablePanoramas.ToListAsync());
    }

    /// <summary>Həqiqi HTTP/MVC/MFA/rol qatını yalnız loopback GUID DB-yə bağlayır; auth və storage sintetikdir.</summary>
    private static async Task<WebApplication> PanoramaHostAsync(Database fixture, ImageProcessingManager images, Func<bool>? verified = null,
        Action<IServiceCollection>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing", ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Logging.ClearProviders();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped(_ => fixture.Context());
        builder.Services.AddControllers().AddApplicationPart(typeof(AdminTablePanoramaController).Assembly);
        builder.Services.AddSingleton<IErrorMessageProvider>(new ErrorMessageProvider());
        builder.Services.AddSingleton(Mock.Of<ICriticalEventReporter>());
        builder.Services.AddAuthentication("feedback-test").AddScheme<AuthenticationSchemeOptions, FeedbackTestAuthentication>("feedback-test", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
        builder.Services.AddScoped<IPermissionCacheService>(provider =>
        {
            var db = provider.GetRequiredService<ECafeDbContext>();
            var mock = new Mock<IPermissionCacheService>();
            mock.Setup(value => value.GetPermissionsAsync(It.IsAny<int>())).Returns((int role) =>
                db.RolePermissions.Where(row => row.RoleId == role).Select(row => row.PermissionId).ToListAsync());
            return mock.Object;
        });
        builder.Services.AddScoped<IUserRestaurantAccessCache>(provider =>
        {
            var db = provider.GetRequiredService<ECafeDbContext>();
            var mock = new Mock<IUserRestaurantAccessCache>();
            mock.Setup(value => value.GetActiveRoleIdAsync(It.IsAny<int>(), It.IsAny<int>())).Returns((int actor, int restaurant) =>
                db.UserRestaurants.Where(row => row.UserId == actor && row.RestaurantId == restaurant && row.IsActive)
                    .Select(row => (int?)row.RoleId).SingleOrDefaultAsync());
            return mock.Object;
        });
        var mfa = new Mock<IMfaService>();
        mfa.Setup(value => value.IsSessionVerifiedAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => verified?.Invoke() ?? true);
        builder.Services.AddSingleton(mfa.Object);
        builder.Services.AddSingleton<IOptions<MfaOptions>>(Options.Create(new MfaOptions { RequireForSuperAdmins = true }));
        builder.Services.AddScoped<ITablePanoramaService>(provider => PanoramaService(provider.GetRequiredService<ECafeDbContext>(), images,
            http: provider.GetRequiredService<IHttpContextAccessor>()));
        configure?.Invoke(builder.Services);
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
}
