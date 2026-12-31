using System.Security.Claims;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.Reservation.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.Restaurant;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task PreselectionMigrationDefaultsExistingRestaurantsToOffWithoutTouchingOrdersOrStock()
    {
        await using var f = await PreselectionDatabaseAsync();
        await using var db = f.Context();
        var migration = new ECafe.Infrastructure.Migrations.ReservationPreselectionSetting();
        var generator = db.GetService<IMigrationsSqlGenerator>();
        foreach (var command in generator.Generate(migration.DownOperations, db.Model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.UpOperations, db.Model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        var restaurant = await db.Restaurants.AsNoTracking().SingleAsync();
        Assert.False(restaurant.ReservationPreselectionEnabled);
        Assert.Equal(1, restaurant.ReservationPreselectionVersion);
        Assert.Equal(2, await db.Orders.CountAsync());
        Assert.Equal(1m, (await db.InventoryItems.SingleAsync()).QuantityOnHand);
    }

    [StockPostgresFact]
    public async Task PreselectionTwoManagersWithTheSameVersionCannotOverwriteOneAnother()
    {
        await using var f = await PreselectionDatabaseAsync();
        await using var first = f.Context();
        await using var second = f.Context();
        var audit = new Mock<IAuditLogService>();
        var results = await Task.WhenAll(TryPreselectionDisableAsync(PreselectionService(first, audit.Object, 1001)),
            TryPreselectionDisableAsync(PreselectionService(second, audit.Object, 1002)));
        Assert.Single(results, error => error == null);
        Assert.Single(results, error => error?.Code == ErrorCode.PreselectionSettingChanged);
        Assert.Single(audit.Invocations);
        await using var read = f.Context();
        var row = await read.Restaurants.SingleAsync();
        Assert.False(row.ReservationPreselectionEnabled);
        Assert.Equal(2, row.ReservationPreselectionVersion);
        Assert.Equal(2, await read.Orders.CountAsync());
        Assert.Empty(await read.Payments.ToListAsync());
        Assert.Equal(1m, (await read.InventoryItems.SingleAsync()).QuantityOnHand);
    }

    [StockPostgresFact]
    public async Task PreselectionAuditFailureRollsBackTheSettingAndVersionInTheSameTransaction()
    {
        await using var f = await PreselectionDatabaseAsync();
        await using var write = f.Context();
        var audit = new Mock<IAuditLogService>();
        audit.Setup(service => service.RecordRestaurantActionAsync(1001, It.IsAny<string>(), It.IsAny<object>(),
            It.IsAny<string>(), It.IsAny<long?>(), It.IsAny<string?>())).ThrowsAsync(new InvalidOperationException("test audit failure"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => PreselectionService(write, audit.Object).SetAsync(1001, new(false, 1), default));
        await using var read = f.Context();
        var row = await read.Restaurants.SingleAsync();
        Assert.True(row.ReservationPreselectionEnabled);
        Assert.Equal(1, row.ReservationPreselectionVersion);
    }

    [StockPostgresFact]
    public async Task PreselectionFreshScalarDoesNotReuseTheTrackedRestaurantBeforeTheSettingLock()
    {
        await using var f = await PreselectionDatabaseAsync();
        await using var reader = f.Context();
        var stale = await reader.Restaurants.SingleAsync();
        await using var blocker = f.Context();
        await using var transaction = await blocker.Database.BeginTransactionAsync();
        await new RestaurantRepository(blocker).AcquireScheduleLockAsync(1001);
        var row = await blocker.Restaurants.SingleAsync();
        row.ReservationPreselectionEnabled = false;
        row.ReservationPreselectionVersion++;
        await blocker.SaveChangesAsync();
        var pending = ReadLockedPreselectionAsync(reader);
        await transaction.CommitAsync();
        Assert.False(await pending.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(stale.ReservationPreselectionEnabled);
    }

    [StockPostgresFact]
    public async Task PreselectionRechecksARevokedAssignmentAfterWaitingForRestaurantLock()
    {
        await using var f = await PreselectionDatabaseAsync();
        await using var blocker = f.Context();
        await using var transaction = await blocker.Database.BeginTransactionAsync();
        await new RestaurantRepository(blocker).AcquireScheduleLockAsync(1001);
        await using var write = f.Context();
        var audit = new Mock<IAuditLogService>();
        var pending = PreselectionService(write, audit.Object).SetAsync(1001, new(false, 1), default);
        (await blocker.UserRestaurants.SingleAsync(row => row.UserId == 1001)).IsActive = false;
        await blocker.SaveChangesAsync();
        await transaction.CommitAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => pending.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Empty(audit.Invocations);
    }

    /// <summary>Yalniz bu sinaqin GUID-li bazasinda iki menecer, cihaz ve aktiv muqavile qurur; istehsala aid konfigurasiya oxumur.</summary>
    private static async Task<Database> PreselectionDatabaseAsync()
    {
        var fixture = await Database.CreateAsync(1m);
        await using var db = fixture.Context();
        var restaurant = await db.Restaurants.SingleAsync();
        restaurant.ReservationPreselectionEnabled = true;
        foreach (var user in await db.Users.ToListAsync())
        {
            user.RoleId = (int)RoleCode.Manager;
            user.SessionVersion = 1;
            (await db.UserRestaurants.SingleAsync(row => row.UserId == user.Id)).RoleId = (int)RoleCode.Manager;
            db.UserRefreshTokens.Add(new UserRefreshToken { UserId = user.Id, SessionId = "preselection-device",
                TokenHash = "preselection-test-" + user.Id, ExpiresAt = DateTime.UtcNow.AddDays(1) });
        }
        if (!await db.RolePermissions.AnyAsync(row => row.RoleId == 3 && row.PermissionId == (int)PermissionCode.EditRestaurantInfo))
            db.RolePermissions.Add(new RolePermission { RoleId = 3, PermissionId = (int)PermissionCode.EditRestaurantInfo });
        db.RestaurantContracts.Add(new RestaurantContract { RestaurantId = 1001, ContractNumber = "preselection-test",
            PaymentPolicyId = 1, StartDate = DateTime.UtcNow.AddDays(-1), StatusId = StatusIds.Contract(ContractStatus.Active) });
        await db.SaveChangesAsync();
        return fixture;
    }

    /// <summary>Real PostgreSQL repository ve transaction istifade edir; xarici servis ve canli hesab yoxdur.</summary>
    private static ReservationPreselectionManager PreselectionService(ECafeDbContext db, IAuditLogService audit, int actor = 1001)
    {
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(AuthenticationClaimTypes.UserId, actor.ToString()), new Claim(AuthenticationClaimTypes.SessionVersion, "1"),
            new Claim(AuthenticationClaimTypes.SessionId, "preselection-device"),
            new Claim(ClaimTypes.Role, "3")], "test")) };
        http.Request.Headers[RequestHeaderNames.ActiveRestaurantId] = "1001";
        http.Request.Headers[RequestHeaderNames.ActiveRoleId] = "3";
        return new(new RestaurantRepository(db), new UserRepository(db), new UserRefreshTokenRepository(db),
            new BaseRepository<RolePermission>(db), new Transactions(db), audit,
            Mock.Of<IHttpContextAccessor>(accessor => accessor.HttpContext == http), TimeProvider.System, PackageAccessFixture.For(db));
    }

    /// <summary>Eyni versiyali iki sorgunun yalniz biri ugurlu ola biler; biznes konfliktini sinaqa qaytarir.</summary>
    private static async Task<BusinessRuleException?> TryPreselectionDisableAsync(ReservationPreselectionManager service)
    {
        try { await service.SetAsync(1001, new(false, 1), default); return null; }
        catch (BusinessRuleException exception) { return exception; }
    }

    /// <summary>Create ile eyni restoran kilidinden sonra scalar oxunusun evvelki tracked flag-i yenilemediyini yoxlayir.</summary>
    private static async Task<bool?> ReadLockedPreselectionAsync(ECafeDbContext db)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var repository = new RestaurantRepository(db);
        await repository.AcquireScheduleLockAsync(1001);
        var enabled = await repository.GetReservationPreselectionEnabledAsync(1001);
        await transaction.CommitAsync();
        return enabled;
    }
}
