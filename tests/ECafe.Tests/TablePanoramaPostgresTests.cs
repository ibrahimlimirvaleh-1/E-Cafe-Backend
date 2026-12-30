using System.Security.Claims;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.File;
using ECafe.Application.DTOs.TablePanorama;
using ECafe.Application.Services.FileAccess.Concrete;
using ECafe.Application.Services.ImageProcessing.Concrete;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Application.Services.TablePanoramas;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Migrations;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.File;
using ECafe.Infrastructure.Repositories.FileType;
using ECafe.Infrastructure.Repositories.Restaurant;
using ECafe.Infrastructure.Repositories.Table;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Infrastructure.Repositories.UserRestaurant;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;
using Moq;
using Npgsql;
using Xunit;
using Panorama = ECafe.Domain.Entities.TablePanorama;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task TablePanoramaDefaultsOffAndEnableDoesNotRequireAllTablesOrChangeReservations()
    {
        await using var fixture = await PanoramaFixtureAsync();
        await using var db = fixture.Context();
        using var images = new ImageProcessingManager(new ConfigurationBuilder().Build());
        var service = PanoramaService(db, images);
        var initial = await service.ContextAsync(1001, false, default);
        Assert.False(initial.Enabled);
        Assert.Equal(1, initial.SettingVersion);
        Assert.True(initial.CanManage);
        Assert.Equal(9, initial.UploadPolicy!.FileTypeId);
        Assert.Equal(10485760, initial.UploadPolicy.MaxBytes);
        Assert.All(initial.Tables, row => Assert.False(row.HasPanorama));
        Assert.Empty((await service.PublicAsync(1001, default)).Items);
        var enabled = await service.SettingAsync(1001, new(Guid.NewGuid(), 1, true), default);
        Assert.Equal(2, enabled.Version);
        Assert.Empty((await service.PublicAsync(1001, default)).Items);
        Assert.Empty(await db.Orders.ToListAsync());
        Assert.Empty(await db.Reservations.ToListAsync());
        Assert.False((await db.Restaurants.SingleAsync(row => row.Id == 2002)).TablePanoramaEnabled);
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [StockPostgresTheory]
    [InlineData(1001, 5)]
    [InlineData(1003, 3)]
    [InlineData(1006, 2)]
    [InlineData(1007, 4)]
    [InlineData(1008, 6)]
    public async Task TablePanoramaOnlyAdminCanWriteAndManagerIsOwnRestaurantReadonly(int actor, int role)
    {
        await using var fixture = await PanoramaFixtureAsync();
        await using var db = fixture.Context();
        using var images = new ImageProcessingManager(new ConfigurationBuilder().Build());
        var service = PanoramaService(db, images, actor, role, 1001);
        await Assert.ThrowsAsync<ForbiddenException>(() => service.SettingAsync(1001, new(Guid.NewGuid(), 1, true), default));
        if (role == 3)
        {
            var own = await service.ContextAsync(1001, true, default);
            Assert.False(own.CanManage);
            Assert.Null(own.UploadPolicy);
            await Assert.ThrowsAsync<ForbiddenException>(() => service.ContextAsync(2002, true, default));
        }
        else await Assert.ThrowsAsync<ForbiddenException>(() => service.ContextAsync(1001, true, default));
        Assert.Empty(await db.TablePanoramaOperations.ToListAsync());
    }

    [StockPostgresFact]
    public async Task TablePanoramaAttachOffReadEnableDisableRestoreReplaceDeleteKeepFilesAndVersionHistorySeparate()
    {
        await using var fixture = await PanoramaFixtureAsync();
        using var images = new ImageProcessingManager(new ConfigurationBuilder().Build());
        int first, second;
        await using (var db = fixture.Context())
        {
            first = await PanoramaFileAsync(db);
            second = await PanoramaFileAsync(db);
            var service = PanoramaService(db, images);
            var saved = await service.SaveAsync(1001, 4001, new(Guid.NewGuid(), 0, first), default);
            Assert.Equal(1, saved.Version);
            Assert.Empty((await service.PublicAsync(1001, default)).Items);
            Assert.NotEmpty((await service.ImageAsync(1001, 4001, 1, "admin", default)).Bytes);
            Assert.NotEmpty((await PanoramaService(db, images, 1003, 3, 1001).ImageAsync(1001, 4001, 1, "manager", default)).Bytes);
            await Assert.ThrowsAsync<NotFoundException>(() => service.ImageAsync(1001, 4001, 1, "public", default));
            await service.SettingAsync(1001, new(Guid.NewGuid(), 1, true), default);
            Assert.Equal(4001, Assert.Single((await service.PublicAsync(1001, default)).Items).TableId);
            await service.SettingAsync(1001, new(Guid.NewGuid(), 2, false), default);
            Assert.Empty((await service.PublicAsync(1001, default)).Items);
            Assert.Equal(first, (await db.TablePanoramas.SingleAsync()).FileId);
            await service.SettingAsync(1001, new(Guid.NewGuid(), 3, true), default);
            Assert.Single((await service.PublicAsync(1001, default)).Items);
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.SaveAsync(1001, 4001, new(Guid.NewGuid(), 0, second), default));
            Assert.Equal(first, (await db.TablePanoramas.SingleAsync()).FileId);
            var replaced = await service.SaveAsync(1001, 4001, new(Guid.NewGuid(), 1, second), default);
            Assert.Equal(2, replaced.Version);
            await Assert.ThrowsAsync<NotFoundException>(() => service.ImageAsync(1001, 4001, 1, "public", default));
            await service.DeleteAsync(1001, 4001, new(Guid.NewGuid(), 2), default);
            Assert.Empty((await service.PublicAsync(1001, default)).Items);
            Assert.Equal(3, (await db.TablePanoramas.SingleAsync()).Version);
            Assert.Null((await db.TablePanoramas.SingleAsync()).FileId);
        }
        await using var check = fixture.Context();
        Assert.False((await check.Files.SingleAsync(row => row.Id == first)).IsDeleted);
        Assert.False((await check.Files.SingleAsync(row => row.Id == second)).IsDeleted);
        Assert.Equal(3, Assert.Single((await PanoramaService(check, images).ContextAsync(1001, false, default)).Tables, row => row.TableId == 4001).Version);
    }

    [StockPostgresFact]
    public async Task TablePanoramaGenericUrlsAndReattachmentCannotExposeOrDeleteBoundPrivateMedia()
    {
        await using var fixture = await PanoramaFixtureAsync();
        await using var db = fixture.Context();
        using var images = new ImageProcessingManager(new ConfigurationBuilder().Build());
        var id = await PanoramaFileAsync(db);
        var service = PanoramaService(db, images);
        await service.SaveAsync(1001, 4001, new(Guid.NewGuid(), 0, id), default);
        var files = new FileRepository(db);
        Assert.True(await files.IsAttachedAsync(id));
        Assert.Null(await files.GetAttachableByIdAsync(id));
        var file = (await files.GetWithUsageByIdAsync(id))!;
        Assert.Null(await files.GetPublicByTokenAsync(file.Token));
        var policy = new FileAccessPolicy(PanoramaHttp(), Mock.Of<IAuthorizationService>());
        await Assert.ThrowsAsync<ForbiddenException>(() => policy.EnsureCurrentUserCanAccessAsync(file));
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.SaveAsync(1001, 4002, new(Guid.NewGuid(), 0, id), default));
        await Assert.ThrowsAsync<NotFoundException>(() => service.SaveAsync(1001, 4003, new(Guid.NewGuid(), 0, id), default));
        file.FileTypeId = 1;
        await Assert.ThrowsAsync<BusinessRuleException>(() => db.SaveChangesAsync());
    }

    [StockPostgresFact]
    public async Task TablePanoramaSameUuidConcurrentRequestsCreateOneReceiptAndHistoricalReplaySurvivesLaterChanges()
    {
        await using var fixture = await PanoramaFixtureAsync();
        using var images = new ImageProcessingManager(new ConfigurationBuilder().Build());
        var request = new TablePanoramaSettingRequest(Guid.NewGuid(), 1, true);
        // İki həqiqi bağlantı eyni UUID-ni paralel göndərir.
        async Task<TablePanoramaReceipt> Apply()
        {
            await using var db = fixture.Context();
            return await PanoramaService(db, images).SettingAsync(1001, request, default);
        }
        var results = await Task.WhenAll(Task.Run(Apply), Task.Run(Apply));
        Assert.Equal(results[0], results[1]);
        await using var read = fixture.Context();
        var service = PanoramaService(read, images);
        await service.SettingAsync(1001, new(Guid.NewGuid(), 2, false), default);
        Assert.Equal(results[0], await service.SettingAsync(1001, request, default));
        Assert.Equal(results[0], await service.ByRequestAsync(1001, request.RequestId, default));
        Assert.False((await service.ContextAsync(1001, false, default)).Enabled);
        Assert.Equal(2, await read.TablePanoramaOperations.CountAsync());
        Assert.Equal(ErrorCode.TablePanoramaRequestConflict, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.SettingAsync(1001, request with { Enabled = false }, default))).Code);
        await Assert.ThrowsAsync<NotFoundException>(() => service.ByRequestAsync(2002, request.RequestId, default));
    }

    [StockPostgresFact]
    public async Task TablePanoramaDifferentIntentVersionRaceHasOneWinnerAndInvalidReplacementKeepsOriginal()
    {
        await using var fixture = await PanoramaFixtureAsync();
        using var images = new ImageProcessingManager(new ConfigurationBuilder().Build());
        // Ayrı UUID və DB bağlantıları köhnə eyni versiyanı overwrite edə bilməz.
        async Task<Exception?> Apply()
        {
            await using var db = fixture.Context();
            return await AttemptAsync(() => PanoramaService(db, images).SettingAsync(1001, new(Guid.NewGuid(), 1, true), default));
        }
        var results = await Task.WhenAll(Task.Run(Apply), Task.Run(Apply));
        Assert.Single(results, row => row is null);
        Assert.Equal(ErrorCode.TablePanoramaChanged, Assert.IsType<BusinessRuleException>(Assert.Single(results, row => row != null)).Code);
        await using var read = fixture.Context();
        var id = await PanoramaFileAsync(read);
        var service = PanoramaService(read, images);
        await service.SaveAsync(1001, 4001, new(Guid.NewGuid(), 0, id), default);
        var bad = PanoramaStorage(TablePanoramaImageTests.Bytes(32, 32));
        await Assert.ThrowsAsync<NotFoundException>(() => PanoramaService(read, images, storage: bad.Object)
            .SaveAsync(1001, 4001, new(Guid.NewGuid(), 1, id), default));
        Assert.Equal(id, (await read.TablePanoramas.SingleAsync()).FileId);
        Assert.Equal(1, (await read.TablePanoramas.SingleAsync()).Version);
    }

    [StockPostgresFact]
    public async Task TablePanoramaDisableDuringStorageReadBlocksLatePublicBytes()
    {
        await using var fixture = await PanoramaFixtureAsync();
        using var images = new ImageProcessingManager(new ConfigurationBuilder().Build());
        await using (var setup = fixture.Context())
        {
            var service = PanoramaService(setup, images);
            await service.SaveAsync(1001, 4001, new(Guid.NewGuid(), 0, await PanoramaFileAsync(setup)), default);
            await service.SettingAsync(1001, new(Guid.NewGuid(), 1, true), default);
        }
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var storage = PanoramaStorage();
        storage.Setup(value => value.GetFileAsync(It.IsAny<string>())).Returns(async () =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(15));
            return new GetFileResponse(TablePanoramaImageTests.Bytes(), "image/png");
        });
        await using var read = fixture.Context();
        var pending = PanoramaService(read, images, storage: storage.Object).ImageAsync(1001, 4001, 1, "public", default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await using (var toggle = fixture.Context())
            await PanoramaService(toggle, images).SettingAsync(1001, new(Guid.NewGuid(), 2, false), default);
        release.TrySetResult();
        await Assert.ThrowsAsync<NotFoundException>(() => pending);
    }

    [StockPostgresFact]
    public async Task TablePanoramaReceiptImmutabilityAndLossyDownAreProtectedInEfAndDatabase()
    {
        await using var fixture = await PanoramaFixtureAsync();
        using var images = new ImageProcessingManager(new ConfigurationBuilder().Build());
        await using (var setup = fixture.Context())
        {
            foreach (var sql in new AddTablePanoramas().UpOperations.OfType<SqlOperation>()) await setup.Database.ExecuteSqlRawAsync(sql.Sql);
            await PanoramaService(setup, images).SettingAsync(1001, new(Guid.NewGuid(), 1, true), default);
            (await setup.TablePanoramaOperations.SingleAsync()).Version++;
            await Assert.ThrowsAsync<InvalidOperationException>(() => setup.SaveChangesAsync());
        }
        await using var db = fixture.Context();
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("DELETE FROM ops.table_panorama_operations"));
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("UPDATE ops.table_panorama_operations SET version=99"));
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(new AddTablePanoramas().DownOperations.OfType<SqlOperation>().First().Sql));
    }

    /// <summary>Hazır GUID bazasına yalnız sintetik masalar əlavə edir; real restoran məzmununu dəyişmir.</summary>
    private static async Task<Database> PanoramaFixtureAsync()
    {
        var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        db.Tables.AddRange(new Table { Id = 4001, RestaurantId = 1001, TableNo = 1, Capacity = 2, IsActive = true },
            new Table { Id = 4002, RestaurantId = 1001, TableNo = 2, Capacity = 4, IsActive = true },
            new Table { Id = 4003, RestaurantId = 2002, TableNo = 1, Capacity = 2, IsActive = true });
        await db.SaveChangesAsync();
        return fixture;
    }

    /// <summary>Native dekoderin oxuyacağı kiçik private fayl fixture-i yaradır; storage upload və provayder yoxdur.</summary>
    private static async Task<int> PanoramaFileAsync(ECafeDbContext db)
    {
        var row = new Domain.Entities.File { Name = "synthetic-panorama", Token = Guid.NewGuid().ToString("N"),
            Extension = ".png", Size = TablePanoramaImageTests.Bytes().Length, Url = "", FileTypeId = 9, CreatedBy = "1005" };
        db.Files.Add(row);
        await db.SaveChangesAsync();
        return row.Id;
    }

    /// <summary>Yalnız test actor/profil kontekstini qurur; backend canlı icazəni yenə GUID bazadan yoxlayır.</summary>
    private static IHttpContextAccessor PanoramaHttp(int actor = 1005, int role = 1, int? restaurant = null)
    {
        var context = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            { new Claim("userId", actor.ToString()), new Claim(ClaimTypes.Role, role.ToString()),
                new Claim("sessionVersion", "0"), new Claim("sessionId", Session) }, "panorama-test")) };
        context.Request.Headers["X-Active-Role-Id"] = role.ToString();
        if (restaurant.HasValue) context.Request.Headers["X-Active-Restaurant-Id"] = restaurant.Value.ToString();
        return Mock.Of<IHttpContextAccessor>(value => value.HttpContext == context);
    }

    /// <summary>Eyni actual repository, transaction və auth xidmətlərini testdə xarici storage əvəzinə yaddaş ilə birləşdirir.</summary>
    private static TablePanoramaManager PanoramaService(ECafeDbContext db, ImageProcessingManager images,
        int actor = 1005, int role = 1, int? restaurant = null, IMinioService? storage = null,
        IHttpContextAccessor? http = null)
    {
        var sessions = new UserRefreshTokenRepository(db);
        var access = new TablePanoramaAccess(new UserRepository(db), sessions, new UserRestaurantRepository(db),
            new BaseRepository<RolePermission>(db), http ?? PanoramaHttp(actor, role, restaurant), TimeProvider.System);
        return new(new RestaurantRepository(db), new TableRepository(db), new BaseRepository<Panorama>(db),
            new BaseRepository<TablePanoramaOperation>(db), new BaseRepository<AuditLog>(db), new Transactions(db), sessions,
            access, new TablePanoramaMedia(new FileRepository(db), new FileTypeRepository(db), storage ?? PanoramaStorage().Object, images),
            TimeProvider.System, PackageAccessFixture.For(db));
    }

    /// <summary>İstehsal storage-a çıxmadan yalnız sintetik eyni ölçülü rasteri qaytarır.</summary>
    private static Mock<IMinioService> PanoramaStorage(byte[]? bytes = null)
    {
        var storage = new Mock<IMinioService>();
        storage.Setup(value => value.GetFileAsync(It.IsAny<string>())).ReturnsAsync(new GetFileResponse(bytes ?? TablePanoramaImageTests.Bytes(), "image/png"));
        return storage;
    }
}
