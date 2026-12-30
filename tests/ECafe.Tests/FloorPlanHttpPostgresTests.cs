using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ECafe.Application.DTOs.FloorPlans;
using ECafe.Application.Services.FloorPlans;
using ECafe.Application.Services.ImageProcessing.Concrete;
using ECafe.Domain.Entities;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Migrations;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.Restaurant;
using ECafe.Infrastructure.Repositories.Table;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Infrastructure.Repositories.UserRestaurant;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    private const string PublicPlan = "/api/v1/public/restaurants/1001/floor-plan";
    private const string ManagerPlan = "/api/v1/restaurants/1001/floor-plan";
    private const string AdminPlan = "/api/v1/admin/restaurants/1001/floor-plan";

    [StockPostgresFact]
    public async Task FloorPlanMigrationAppliesOnPostgresAndProtectsStoredPlanDataFromRollback()
    {
        await using var fixture = await PanoramaFixtureAsync();
        await using var db = fixture.Context();
        var migration = new AddRestaurantFloorPlans { ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL" };
        var generator = db.GetService<IMigrationsSqlGenerator>();
        foreach (var command in generator.Generate(migration.DownOperations, db.Model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.UpOperations, db.Model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        Assert.False(db.Database.HasPendingModelChanges());
        db.Set<RestaurantFloorPlan>().Add(new() { RestaurantId = 1001, Enabled = true, Version = 1 });
        await db.SaveChangesAsync();
        var guard = generator.Generate(migration.DownOperations, db.Model).First();
        var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlRawAsync(guard.CommandText));
        Assert.Equal("P0001", error.SqlState);
        Assert.True((await db.Set<RestaurantFloorPlan>().AsNoTracking().SingleAsync()).Enabled);
    }

    [StockPostgresFact]
    public async Task FloorPlanHttpGuardsTenantAndRevokesOldMediaWhileKeepingTheStoredPlan()
    {
        await using var fixture = await PanoramaFixtureAsync();
        using var processor = new ImageProcessingManager(new ConfigurationBuilder().Build());
        await using var app = await PanoramaHostAsync(fixture, processor, configure: services =>
            AddFloorPlan(services, processor));
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        Assert.Null((await client.GetFromJsonAsync<FloorPlanPublicResponse>(PublicPlan))!.Plan);

        FeedbackHttpActor(client, 1003, 1001);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(AdminPlan)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/restaurants/2002/floor-plan")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await ReplacePlanAsync(client, 0, Guid.NewGuid())).StatusCode);
        FeedbackHttpActor(client, 1005);
        await SetFloorPlanAsync(client, 0, true);
        FeedbackHttpActor(client, 1003, 1001);
        var uploadId = Guid.NewGuid();
        var uploadBytes = TablePanoramaImageTests.Bytes(48, 80);
        using var uploaded = await ReplacePlanAsync(client, 1, uploadId, imageBytes: uploadBytes);
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        var uploadReceipt = await uploaded.Content.ReadFromJsonAsync<FloorPlanReceipt>();
        using var replay = await ReplacePlanAsync(client, 1, uploadId, imageBytes: uploadBytes);
        Assert.True(replay.StatusCode == HttpStatusCode.OK, await replay.Content.ReadAsStringAsync());
        Assert.Equal(uploadReceipt, await replay.Content.ReadFromJsonAsync<FloorPlanReceipt>());
        Assert.Equal(uploadReceipt, await client.GetFromJsonAsync<FloorPlanReceipt>(ManagerPlan + "/operations/" + uploadId));
        Assert.Equal(HttpStatusCode.Conflict, (await ReplacePlanAsync(client, 1, uploadId,
            imageBytes: TablePanoramaImageTests.Bytes(49, 80))).StatusCode);

        var invalid = new FloorPlanPointsRequest(Guid.NewGuid(), 2, [new(4003, 0.5m, 0.5m)]);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(ManagerPlan + "/points", invalid)).StatusCode);
        var valid = invalid with { RequestId = Guid.NewGuid(), Points = [new(4001, 0.25m, 0.75m), new(4002, 1, 0)] };
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(ManagerPlan + "/points", valid)).StatusCode);
        await using (var db = fixture.Context())
        {
            var inactive = await db.Tables.SingleAsync(row => row.Id == 4002);
            inactive.IsActive = false;
            await db.SaveChangesAsync();
        }

        client.DefaultRequestHeaders.Clear();
        var plan = (await client.GetFromJsonAsync<FloorPlanPublicResponse>(PublicPlan))!.Plan!;
        Assert.Equal(new FloorPlanPublicPoint(4001, 1, 2, 0.25m, 0.75m), Assert.Single(plan.Points));
        using var media = await client.GetAsync(plan.ImageUrl);
        Assert.Equal(HttpStatusCode.OK, media.StatusCode);
        Assert.Equal("image/png", media.Content.Headers.ContentType!.MediaType);
        Assert.True(media.Headers.CacheControl!.NoStore && media.Headers.CacheControl.Private);
        Assert.Equal("nosniff", Assert.Single(media.Headers.GetValues("X-Content-Type-Options")));

        FeedbackHttpActor(client, 1005);
        await SetFloorPlanAsync(client, 3, false);
        client.DefaultRequestHeaders.Clear();
        Assert.Null((await client.GetFromJsonAsync<FloorPlanPublicResponse>(PublicPlan))!.Plan);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(plan.ImageUrl)).StatusCode);
        FeedbackHttpActor(client, 1003, 1001);
        var manager = (await client.GetFromJsonAsync<FloorPlanContextResponse>(ManagerPlan))!;
        Assert.True(manager.HasPlan);
        Assert.False(manager.CanManage);
        Assert.Equal(plan.Points.Single(), manager.Plan!.Points.Single());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(manager.Plan.ImageUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(ManagerPlan + "/points", valid with
            { RequestId = Guid.NewGuid(), ExpectedVersion = 4 })).StatusCode);
        using var disabledDelete = new HttpRequestMessage(HttpMethod.Delete, ManagerPlan)
        {
            Content = JsonContent.Create(new FloorPlanDeleteRequest(Guid.NewGuid(), 4))
        };
        Assert.Equal(HttpStatusCode.Conflict, (await client.SendAsync(disabledDelete)).StatusCode);

        FeedbackHttpActor(client, 1005);
        await SetFloorPlanAsync(client, 4, true);
        client.DefaultRequestHeaders.Clear();
        var restored = (await client.GetFromJsonAsync<FloorPlanPublicResponse>(PublicPlan))!.Plan!;
        Assert.Equal(plan.Points.Single(), restored.Points.Single());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(plan.ImageUrl)).StatusCode);

        FeedbackHttpActor(client, 1003, 1001);
        Assert.Equal(HttpStatusCode.Conflict, (await ReplacePlanAsync(client, 5, Guid.NewGuid(), invalidImage: true)).StatusCode);
        Assert.Equal(plan.Points.Single(), (await client.GetFromJsonAsync<FloorPlanPublicResponse>(PublicPlan))!.Plan!.Points.Single());
        Assert.Equal(HttpStatusCode.OK, (await ReplacePlanAsync(client, 5, Guid.NewGuid())).StatusCode);
        var replaced = (await client.GetFromJsonAsync<FloorPlanPublicResponse>(PublicPlan))!.Plan!;
        Assert.Empty(replaced.Points);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(restored.ImageUrl)).StatusCode);
        using var delete = new HttpRequestMessage(HttpMethod.Delete, ManagerPlan)
        {
            Content = JsonContent.Create(new FloorPlanDeleteRequest(Guid.NewGuid(), 6))
        };
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(delete)).StatusCode);
        Assert.Null((await client.GetFromJsonAsync<FloorPlanPublicResponse>(PublicPlan))!.Plan);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(replaced.ImageUrl)).StatusCode);
    }

    [StockPostgresFact]
    public async Task FloorPlanHttpConcurrentDisableAndReplaceDoNotApplyAgainstTheSameVersion()
    {
        await using var fixture = await PanoramaFixtureAsync();
        using var processor = new ImageProcessingManager(new ConfigurationBuilder().Build());
        await using var app = await PanoramaHostAsync(fixture, processor, configure: services =>
            AddFloorPlan(services, processor));
        using var admin = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        using var manager = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        FeedbackHttpActor(admin, 1005);
        FeedbackHttpActor(manager, 1003, 1001);
        await SetFloorPlanAsync(admin, 0, true);
        var results = await Task.WhenAll(admin.PutAsJsonAsync(AdminPlan + "/setting", new FloorPlanSettingRequest(Guid.NewGuid(), 1, false)),
            ReplacePlanAsync(manager, 1, Guid.NewGuid()));
        Assert.Single(results, result => result.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, result => result.StatusCode == HttpStatusCode.Conflict);
        var current = (await admin.GetFromJsonAsync<FloorPlanContextResponse>(AdminPlan))!;
        Assert.Equal(2, current.Version);
        if (current.Enabled) await SetFloorPlanAsync(admin, 2, false);
        Assert.Null((await manager.GetFromJsonAsync<FloorPlanPublicResponse>(PublicPlan))!.Plan);
    }

    /// <summary>Production repository və raster emalını lokal MVC fixture-inə qoşur.</summary>
    private static void AddFloorPlan(IServiceCollection services, ImageProcessingManager processor)
        => services.AddScoped(provider =>
        {
            var db = provider.GetRequiredService<ECafeDbContext>();
            var sessions = new UserRefreshTokenRepository(db);
            var access = new FloorPlanAccess(new UserRepository(db), sessions, new UserRestaurantRepository(db),
                new BaseRepository<RolePermission>(db), provider.GetRequiredService<IHttpContextAccessor>(), TimeProvider.System);
            return new FloorPlanManager(new RestaurantRepository(db), new TableRepository(db), new BaseRepository<RestaurantFloorPlan>(db),
                new BaseRepository<FloorPlanImage>(db), new BaseRepository<FloorPlanMarker>(db), new BaseRepository<FloorPlanOperation>(db),
                new BaseRepository<AuditLog>(db), new Transactions(db), sessions, access, processor, TimeProvider.System, PackageAccessFixture.For(db));
        });

    /// <summary>Yalnız bu testin müvəqqəti restoranında admin ayarını dəyişir.</summary>
    private static async Task SetFloorPlanAsync(HttpClient client, int version, bool enabled)
        => Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(AdminPlan + "/setting",
            new FloorPlanSettingRequest(Guid.NewGuid(), version, enabled))).StatusCode);

    /// <summary>Sintetik tək-kadr şəkli real multipart binder-ə göndərir; canlı fayl istifadə etmir.</summary>
    private static async Task<HttpResponseMessage> ReplacePlanAsync(HttpClient client, int version, Guid id, bool invalidImage = false,
        byte[]? imageBytes = null)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(id.ToString()), "requestId");
        form.Add(new StringContent(version.ToString(CultureInfo.InvariantCulture)), "expectedVersion");
        var file = new ByteArrayContent(imageBytes ?? (invalidImage ? [1, 2, 3] : TablePanoramaImageTests.Bytes(48, 80)));
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "image", "synthetic.png");
        return await client.PutAsync(ManagerPlan + "/image", form);
    }
}
