using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.TablePanorama;
using ECafe.Application.Services.ImageProcessing.Concrete;
using ECafe.Application.Services.RestaurantContract.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.File;
using ECafe.Infrastructure.Repositories.Restaurant;
using ECafe.Infrastructure.Repositories.Table;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Application.Services.TablePanoramas;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task TablePanoramaNoopReceiptsKeepCurrentVersionAndDoNotCreateEmptyBindings()
    {
        await using var fixture = await PanoramaFixtureAsync();
        using var images = new ImageProcessingManager(new ConfigurationBuilder().Build());
        await using var db = fixture.Context();
        var service = PanoramaService(db, images);
        Assert.Equal(1, (await service.SettingAsync(1001, new(Guid.NewGuid(), 1, false), default)).Version);
        var empty = new TablePanoramaDeleteRequest(Guid.NewGuid(), 0);
        var receipt = await service.DeleteAsync(1001, 4001, empty, default);
        Assert.Equal(0, receipt.Version);
        Assert.False(receipt.HasPanorama);
        Assert.Equal(receipt, await service.DeleteAsync(1001, 4001, empty, default));
        Assert.Empty(await db.TablePanoramas.ToListAsync());
        var id = await PanoramaFileAsync(db);
        await service.SaveAsync(1001, 4001, new(Guid.NewGuid(), 0, id), default);
        Assert.Equal(1, (await service.SaveAsync(1001, 4001, new(Guid.NewGuid(), 1, id), default)).Version);
        Assert.Equal(4, await db.TablePanoramaOperations.CountAsync());
    }

    [StockPostgresFact]
    public async Task TablePanoramaDatabaseRejectsNullGeometryAndZeroVersionWithoutChangingStoredMedia()
    {
        await using var fixture = await PanoramaFixtureAsync();
        using var images = new ImageProcessingManager(new ConfigurationBuilder().Build());
        await using var db = fixture.Context();
        var id = await PanoramaFileAsync(db);
        await PanoramaService(db, images).SaveAsync(1001, 4001, new(Guid.NewGuid(), 0, id), default);
        Assert.Equal("23514", (await Assert.ThrowsAsync<Npgsql.PostgresException>(() =>
            db.Database.ExecuteSqlRawAsync("UPDATE ops.table_panoramas SET width = NULL"))).SqlState);
        Assert.Equal("23514", (await Assert.ThrowsAsync<Npgsql.PostgresException>(() =>
            db.Database.ExecuteSqlRawAsync("UPDATE ops.table_panoramas SET version = 0"))).SqlState);
        var row = await db.TablePanoramas.AsNoTracking().SingleAsync();
        Assert.Equal(id, row.FileId);
        Assert.Equal(64, row.Width);
        Assert.Equal(32, row.Height);
        Assert.Equal(1, row.Version);
    }

    [StockPostgresFact]
    public async Task TablePanoramaTwoAdminsHaveOneVersionWinnerAndReceiptOwnershipIsNotShared()
    {
        await using var fixture = await PanoramaFixtureAsync();
        using var images = new ImageProcessingManager(new ConfigurationBuilder().Build());
        await using (var setup = fixture.Context())
        {
            (await setup.Users.SingleAsync(row => row.Id == 1004)).RoleId = 1;
            await setup.SaveChangesAsync();
        }
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        // Fərqli adminlər fərqli user kilidi ilə eyni restoran versiyasına yarışır.
        async Task<Exception?> Apply(int actor, Guid request)
        {
            await using var db = fixture.Context();
            return await AttemptAsync(() => PanoramaService(db, images, actor, 1).SettingAsync(1001, new(request, 1, true), default));
        }
        var results = await Task.WhenAll(Task.Run(() => Apply(1005, first)), Task.Run(() => Apply(1004, second)));
        Assert.Single(results, value => value is null);
        Assert.Equal(ErrorCode.TablePanoramaChanged, Assert.IsType<BusinessRuleException>(Assert.Single(results, value => value is not null)).Code);
        await using var read = fixture.Context();
        var receipt = await read.TablePanoramaOperations.SingleAsync();
        Assert.Equal(2, receipt.Version);
        var other = receipt.ActorUserId == 1004 ? 1005 : 1004;
        await Assert.ThrowsAsync<NotFoundException>(() => PanoramaService(read, images, other, 1).ByRequestAsync(1001, receipt.RequestId, default));
    }

    [StockPostgresFact]
    public async Task TablePanoramaAccessRevocationBlocksReadbackAndOwnerNeedsActualManagerProfile()
    {
        await using var fixture = await PanoramaFixtureAsync();
        using var images = new ImageProcessingManager(new ConfigurationBuilder().Build());
        await using (var db = fixture.Context())
        {
            var owner = await db.UserRestaurants.SingleAsync(row => row.UserId == 1006);
            owner.RoleId = 3;
            await db.SaveChangesAsync();
            var http = PanoramaHttp(1006, 2, 1001);
            http.HttpContext!.Request.Headers["X-Active-Role-Id"] = "3";
            Assert.False((await PanoramaService(db, images, http: http).ContextAsync(1001, true, default)).CanManage);
            await Assert.ThrowsAsync<ForbiddenException>(() => PanoramaService(db, images, http: http).SettingAsync(1001, new(Guid.NewGuid(), 1, true), default));
            http.HttpContext.Request.Headers["X-Active-Role-Id"] = "2";
            await Assert.ThrowsAsync<ForbiddenException>(() => PanoramaService(db, images, http: http).ContextAsync(1001, true, default));
        }
        Guid request = Guid.NewGuid();
        await using (var db = fixture.Context())
        {
            await PanoramaService(db, images).SettingAsync(1001, new(request, 1, true), default);
            (await db.Users.SingleAsync(row => row.Id == 1005)).SessionVersion++;
            await db.SaveChangesAsync();
        }
        await using (var check = fixture.Context())
            await Assert.ThrowsAsync<UnauthorizedException>(() => PanoramaService(check, images).ByRequestAsync(1001, request, default));
        await using (var revoke = fixture.Context())
        {
            (await revoke.UserRestaurants.SingleAsync(row => row.UserId == 1003)).IsActive = false;
            await revoke.SaveChangesAsync();
        }
        await using var read = fixture.Context();
        await Assert.ThrowsAsync<ForbiddenException>(() => PanoramaService(read, images, 1003, 3, 1001).ContextAsync(1001, true, default));
        read.RolePermissions.Remove(await read.RolePermissions.SingleAsync(row => row.RoleId == 3 && row.PermissionId == 18));
        await read.SaveChangesAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => PanoramaService(read, images, 1004, 3, 1001).ContextAsync(1001, true, default));
    }

    [StockPostgresFact]
    public async Task TablePanoramaPublicMetadataDoesNotReadMediaAndTracksTableContractEligibility()
    {
        await using var fixture = await PanoramaFixtureAsync();
        using var images = new ImageProcessingManager(new ConfigurationBuilder().Build());
        await using var db = fixture.Context();
        var service = PanoramaService(db, images);
        await service.SaveAsync(1001, 4001, new(Guid.NewGuid(), 0, await PanoramaFileAsync(db)), default);
        await service.SettingAsync(1001, new(Guid.NewGuid(), 1, true), default);
        var storage = PanoramaStorage();
        var reader = PanoramaService(db, images, storage: storage.Object);
        Assert.Single((await reader.PublicAsync(1001, default)).Items);
        await reader.ContextAsync(1001, false, default);
        storage.Verify(value => value.GetFileAsync(It.IsAny<string>()), Times.Never);
        (await db.Tables.SingleAsync(row => row.Id == 4001)).IsActive = false;
        await db.SaveChangesAsync();
        Assert.Empty((await reader.PublicAsync(1001, default)).Items);
        await Assert.ThrowsAsync<NotFoundException>(() => reader.ImageAsync(1001, 4001, 1, "public", default));
        var contract = await db.RestaurantContracts.SingleAsync(row => row.RestaurantId == 1001);
        contract.IsDeleted = true;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => reader.PublicAsync(1001, default));
        Assert.True((await reader.ContextAsync(1001, false, default)).Enabled);
    }

    [StockPostgresFact]
    public async Task TablePanoramaFailedAuditRollsBackReplacementAndReceiptWithoutDeletingOldFile()
    {
        await using var fixture = await PanoramaFixtureAsync();
        using var images = new ImageProcessingManager(new ConfigurationBuilder().Build());
        int first, next;
        await using (var setup = fixture.Context())
        {
            first = await PanoramaFileAsync(setup);
            next = await PanoramaFileAsync(setup);
            await PanoramaService(setup, images).SaveAsync(1001, 4001, new(Guid.NewGuid(), 0, first), default);
        }
        var request = new TablePanoramaSaveRequest(Guid.NewGuid(), 1, next);
        await using (var db = fixture.Context())
        {
            var failed = new Mock<ECafe.Application.Repository.IBaseRepository<AuditLog>>();
            failed.Setup(value => value.Add(It.IsAny<AuditLog>())).ThrowsAsync(new InvalidOperationException("synthetic audit failure"));
            var http = PanoramaHttp();
            var sessions = new UserRefreshTokenRepository(db);
            var access = new TablePanoramaAccess(new ECafe.Infrastructure.Repositories.User.UserRepository(db), sessions,
                new ECafe.Infrastructure.Repositories.UserRestaurant.UserRestaurantRepository(db), new BaseRepository<RolePermission>(db), http, TimeProvider.System);
            var service = new TablePanoramaManager(new RestaurantRepository(db), new TableRepository(db),
                new BaseRepository<ECafe.Domain.Entities.TablePanorama>(db), new BaseRepository<TablePanoramaOperation>(db),
                failed.Object, new Transactions(db), sessions, access,
                new TablePanoramaMedia(new FileRepository(db), new ECafe.Infrastructure.Repositories.FileType.FileTypeRepository(db), PanoramaStorage().Object, images),
                TimeProvider.System, PackageAccessFixture.For(db));
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAsync(1001, 4001, request, default));
        }
        await using var read = fixture.Context();
        var row = await read.TablePanoramas.SingleAsync();
        Assert.Equal(first, row.FileId);
        Assert.Equal(1, row.Version);
        Assert.Single(await read.TablePanoramaOperations.ToListAsync());
        Assert.False(await read.Files.Where(value => value.Id == first).Select(value => value.IsDeleted).SingleAsync());
        await Assert.ThrowsAsync<NotFoundException>(() => PanoramaService(read, images).ByRequestAsync(1001, request.RequestId, default));
    }

    [StockPostgresTheory]
    [InlineData("valid", null)]
    [InlineData("session", typeof(UnauthorizedException))]
    [InlineData("permission", typeof(ForbiddenException))]
    [InlineData("attachment", typeof(NotFoundException))]
    [InlineData("type", typeof(NotFoundException))]
    [InlineData("token", typeof(NotFoundException))]
    [InlineData("deleted", typeof(NotFoundException))]
    [InlineData("cancelled", typeof(OperationCanceledException))]
    public async Task TablePanoramaGenericDownloadRechecksLiveAccessAndCurrentFileAfterStorage(string change, Type? denied)
    {
        await using var fixture = await PanoramaFixtureAsync();
        int id;
        await using (var setup = fixture.Context()) id = await PanoramaFileAsync(setup);
        await using var db = fixture.Context();
        var sessions = new UserRefreshTokenRepository(db);
        var http = PanoramaHttp();
        var access = new TablePanoramaAccess(new ECafe.Infrastructure.Repositories.User.UserRepository(db), sessions,
            new ECafe.Infrastructure.Repositories.UserRestaurant.UserRestaurantRepository(db),
            new BaseRepository<RolePermission>(db), http, TimeProvider.System);
        var policy = new ECafe.Application.Services.FileAccess.Concrete.FileAccessPolicy(http,
            Mock.Of<Microsoft.AspNetCore.Authorization.IAuthorizationService>(), panoramaAccess: access);
        var storage = PanoramaStorage();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        storage.Setup(value => value.GetFileAsync(It.IsAny<string>())).Returns(async () =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(15));
            return new ECafe.Application.DTOs.File.GetFileResponse(new byte[] { 1, 2, 3 }, "image/png");
        });
        using var cancellation = new CancellationTokenSource();
        var handler = new ECafe.Application.Features.Queries.File.DownloadFileQueryHandler(new FileRepository(db), storage.Object,
            policy, Mock.Of<IContractDocumentGenerator>());
        var pending = handler.Handle(new ECafe.Application.Features.Queries.File.DownloadFileQuery { FileId = id }, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        try
        {
            // İkinci həqiqi bağlantı yalnız storage gözləməsindən sonra hüququ və ya faylın cari vəziyyətini dəyişir.
            await using (var mutate = fixture.Context())
            {
                switch (change)
                {
                    case "session": (await mutate.Users.SingleAsync(row => row.Id == 1005)).SessionVersion++; break;
                    case "permission":
                        mutate.RolePermissions.Remove(await mutate.RolePermissions.SingleAsync(row => row.RoleId == 1 && row.PermissionId == 36));
                        break;
                    case "attachment":
                        mutate.TablePanoramas.Add(new ECafe.Domain.Entities.TablePanorama
                            { TableId = 4001, FileId = id, Version = 1, Width = 64, Height = 32 });
                        break;
                    case "type": (await mutate.Files.SingleAsync(row => row.Id == id)).FileTypeId = 8; break;
                    case "token": (await mutate.Files.SingleAsync(row => row.Id == id)).Token += "-replaced"; break;
                    case "deleted": (await mutate.Files.SingleAsync(row => row.Id == id)).IsDeleted = true; break;
                    case "cancelled": cancellation.Cancel(); break;
                }
                await mutate.SaveChangesAsync();
            }
            release.TrySetResult();
            if (denied is null)
            {
                var result = await pending;
                Assert.Equal(new byte[] { 1, 2, 3 }, result.Bytes);
                Assert.Equal("synthetic-panorama.png", result.FileName);
            }
            else
            {
                var error = await Record.ExceptionAsync(async () => await pending);
                Assert.Equal(denied, error?.GetType());
            }
            storage.Verify(value => value.GetFileAsync(It.IsAny<string>()), Times.Once);
        }
        finally { release.TrySetResult(); }
    }
}
