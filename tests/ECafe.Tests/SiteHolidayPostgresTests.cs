using ECafe.Domain.Enums;
using System.Security.Claims;
using ECafe.Application.Common.Exceptions;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Migrations;
using ECafe.Shared.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task SiteHolidayTwoDifferentAdminsCannotSilentlyOverwriteTheInitialSetting()
    {
        await using var database = await Database.CreateAsync();
        await using (var f = new SiteHolidayFixture(database.Context()))
        {
            await f.SeedAsync();
            f.Db.Users.Add(new User { Id = 7202, Name = "Other", Surname = "Admin", Password = "test", Email = "other-holiday@example.test",
                Phone = "holiday-other", RoleId = 1, SessionVersion = 1, IsActive = true });
            f.Db.UserRefreshTokens.Add(new UserRefreshToken { UserId = 7202, SessionId = "holiday-other", TokenHash = "holiday-other-hash",
                ExpiresAt = DateTime.UtcNow.AddDays(1) });
            await f.Db.SaveChangesAsync();
        }
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(async index =>
        {
            await using var f = new SiteHolidayFixture(database.Context());
            if (index == 1) f.Http.User = new(new ClaimsIdentity([new(AuthenticationClaimTypes.UserId, "7202"), new(ClaimTypes.Role, "1"),
                new(AuthenticationClaimTypes.SessionVersion, "1"), new(AuthenticationClaimTypes.SessionId, "holiday-other")], "test"));
            return await AttemptAsync(() => f.Service.SaveAsync(new(true, index == 0 ? "newyear" : "qurban", 0), default));
        }));
        Assert.Single(results, result => result == null);
        Assert.Equal(ErrorCode.SiteHolidayChanged, Assert.IsType<BusinessRuleException>(Assert.Single(results, result => result != null)).Code);
        await using var read = database.Context();
        var row = Assert.Single(await read.SiteHolidaySettings.ToListAsync());
        Assert.Equal(1, row.Revision);
        Assert.Contains(row.PresetKey, new[] { "newyear", "qurban" });
        Assert.Single(await read.AuditLogs.Where(row => row.Action == "SiteHolidaySettingChanged").ToListAsync());
    }

    [StockPostgresFact]
    public async Task SiteHolidaySettingAndAuditRollBackAfterDatabaseWriteAndCanRetrySameRevision()
    {
        await using var database = await Database.CreateAsync();
        await using (var seed = new SiteHolidayFixture(database.Context())) await seed.SeedAsync();
        await using (var failing = new SiteHolidayFixture(database.Context(new HolidayPostSaveFailure())))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => failing.Service.SaveAsync(new(true, "ramazan", 0), default));
            Assert.Equal(new(false, null, 0, "current"), await failing.Service.GetPublicAsync(default));
        }
        await using (var read = database.Context())
        {
            Assert.Empty(await read.SiteHolidaySettings.ToListAsync());
            Assert.Empty(await read.AuditLogs.ToListAsync());
        }
        await using var retry = new SiteHolidayFixture(database.Context());
        Assert.Equal(1, (await retry.Service.SaveAsync(new(true, "ramazan", 0), default)).Revision);
    }

    [StockPostgresFact]
    public async Task SiteHolidayFreshServiceInstancesReadPersistedSelectionAndDisableKeepsAdminDraftChoicePrivate()
    {
        await using var database = await Database.CreateAsync();
        await using (var f = new SiteHolidayFixture(database.Context()))
        {
            await f.SeedAsync();
            await f.Service.SaveAsync(new(true, "solidarity", 0), default);
        }
        await using (var reload = new SiteHolidayFixture(database.Context()))
        {
            Assert.Equal(new(true, "solidarity", 1, "current"), await reload.Service.GetPublicAsync(default));
            await reload.Service.SaveAsync(new(false, "solidarity", 1), default);
        }
        await using var second = new SiteHolidayFixture(database.Context());
        Assert.Equal("solidarity", (await second.Service.GetAdminAsync(default)).PresetKey);
        Assert.Equal(new(false, null, 2, "current"), await second.Service.GetPublicAsync(default));
    }

    [StockPostgresFact]
    public async Task SiteHolidayAdminAuthorizationIsRecheckedAfterWaitingForTheAccountLock()
    {
        await using var database = await Database.CreateAsync();
        await using (var seed = new SiteHolidayFixture(database.Context())) await seed.SeedAsync();
        await using var blocker = database.Context();
        await using var transaction = await blocker.Database.BeginTransactionAsync();
        await blocker.Database.ExecuteSqlRawAsync("SELECT id FROM auth.users WHERE id = 7201 FOR UPDATE");
        await using var waiting = new SiteHolidayFixture(database.Context());
        var request = waiting.Service.SaveAsync(new(true, "novruz", 0), default);
        await Task.Delay(200);
        Assert.False(request.IsCompleted);
        (await blocker.Users.SingleAsync(row => row.Id == SiteHolidayFixture.UserId)).IsActive = false;
        await blocker.SaveChangesAsync();
        await transaction.CommitAsync();
        await Assert.ThrowsAsync<UnauthorizedException>(() => request);
        await using var read = database.Context();
        Assert.Empty(await read.SiteHolidaySettings.ToListAsync());
    }

    [StockPostgresFact]
    public async Task SiteHolidayRevisionTokenAlsoProtectsAgainstIndependentStaleTrackedUpdates()
    {
        await using var database = await Database.CreateAsync();
        await using (var seed = new SiteHolidayFixture(database.Context()))
        {
            await seed.SeedAsync();
            await seed.Service.SaveAsync(new(true, "newyear", 0), default);
        }
        await using var first = database.Context();
        await using var second = database.Context();
        var a = await first.SiteHolidaySettings.SingleAsync();
        var b = await second.SiteHolidaySettings.SingleAsync();
        a.Revision++;
        a.PresetKey = "novruz";
        await first.SaveChangesAsync();
        b.Revision++;
        b.PresetKey = "qurban";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    [StockPostgresFact]
    public async Task SiteHolidayMigrationIsDefaultOffAndDoesNotOverwriteAnExistingSettingOnApplicationReload()
    {
        await using var database = await Database.CreateAsync();
        await using (var seed = new SiteHolidayFixture(database.Context())) await seed.SeedAsync();
        await using var db = database.Context();
        var migration = new AddSiteHolidaySetting { ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL" };
        Assert.DoesNotContain(migration.UpOperations, operation => operation is Microsoft.EntityFrameworkCore.Migrations.Operations.InsertDataOperation);
        var generator = db.GetService<IMigrationsSqlGenerator>();
        foreach (var command in generator.Generate(migration.DownOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.UpOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        Assert.Empty(await db.SiteHolidaySettings.ToListAsync());
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.True(await db.Users.AnyAsync(row => row.Id == 1001));
        await using (var f = new SiteHolidayFixture(database.Context()))
        {
            Assert.False((await f.Service.GetAdminAsync(default)).Enabled);
            await f.Service.SaveAsync(new(true, "constitution", 0), default);
        }
        await using var afterRestart = new SiteHolidayFixture(database.Context());
        Assert.Equal("constitution", (await afterRestart.Service.GetAdminAsync(default)).PresetKey);
        Assert.True((await afterRestart.Service.GetPublicAsync(default)).Enabled);
    }

    [StockPostgresFact]
    public async Task SiteHolidayDatabaseConstraintsRejectUnknownPresetAndSecondSingletonRow()
    {
        await using var database = await Database.CreateAsync();
        await using (var seed = new SiteHolidayFixture(database.Context())) await seed.SeedAsync();
        foreach (var invalid in new[] { new SiteHolidaySetting { Id = 1, Enabled = true, PresetKey = "remote.js", Revision = 1 },
            new SiteHolidaySetting { Id = 2, Enabled = false, Revision = 1 }, new SiteHolidaySetting { Id = 1, Enabled = true, Revision = 1 } })
        {
            await using var db = database.Context();
            invalid.UpdatedAt = DateTime.UtcNow;
            invalid.UpdatedByUserId = SiteHolidayFixture.UserId;
            db.SiteHolidaySettings.Add(invalid);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
    }
    [StockPostgresFact]
    public async Task SiteHolidayPermissionRevocationWhileWaitingForTheAccountLockCannotCommit()
    {
        await using var database = await Database.CreateAsync();
        await using (var seed = new SiteHolidayFixture(database.Context())) await seed.SeedAsync();
        await using var blocker = database.Context();
        await using var transaction = await blocker.Database.BeginTransactionAsync();
        await blocker.Database.ExecuteSqlRawAsync("SELECT id FROM auth.users WHERE id = 7201 FOR UPDATE");
        await using var waiting = new SiteHolidayFixture(database.Context());
        await waiting.Db.Database.OpenConnectionAsync();
        var pid = ((Npgsql.NpgsqlConnection)waiting.Db.Database.GetDbConnection()).ProcessID;
        var request = waiting.Service.SaveAsync(new(true, "novruz", 0), default);
        var observedWait = false;
        // PostgreSQL-in faktiki Lock gözləməsini müşahidə edir; permission məhz bu maneədən sonra ləğv olunur.
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var count = await blocker.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE pid = {pid} AND wait_event_type = 'Lock'").SingleAsync();
            if (count == 1) { observedWait = true; break; }
            await Task.Delay(25);
        }
        Assert.True(observedWait, "Expected the save to wait for the held user row lock.");
        blocker.RolePermissions.Remove(await blocker.RolePermissions.SingleAsync(row => row.RoleId == (int)RoleCode.SuperAdmin && row.PermissionId == (int)PermissionCode.ManageSiteAppearance));
        await blocker.SaveChangesAsync();
        await transaction.CommitAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => request.WaitAsync(TimeSpan.FromSeconds(10)));
        await using var read = database.Context();
        Assert.Empty(await read.SiteHolidaySettings.ToListAsync());
        Assert.Empty(await read.AuditLogs.ToListAsync());
    }

    [StockPostgresFact]
    public async Task SiteHolidayPlatformPermissionMigrationPreservesExistingGrantsAndRoundTripsOnlyNewCapabilities()
    {
        await using var database = await Database.CreateAsync();
        await using var db = database.Context();
        var oldIds = await db.RolePermissions.Where(row => row.PermissionId <= 28).Select(row => new { row.RoleId, row.PermissionId }).ToListAsync();
        var migration = new AddPlatformManagementPermissions { ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL" };
        Assert.All(migration.UpOperations, operation => Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.InsertDataOperation>(operation));
        var generator = db.GetService<IMigrationsSqlGenerator>();
        foreach (var command in generator.Generate(migration.DownOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        Assert.False(await db.Permissions.AnyAsync(row => row.Id >= 29 && row.Id <= 32));
        Assert.False(await db.RolePermissions.AnyAsync(row => row.PermissionId >= 29 && row.PermissionId <= 32));
        foreach (var command in generator.Generate(migration.UpOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        Assert.Equal(4, await db.Permissions.CountAsync(row => row.Id >= 29 && row.Id <= 32));
        var addedGrants = await db.RolePermissions.Where(row => row.PermissionId >= 29 && row.PermissionId <= 32).ToListAsync();
        Assert.Equal(4, addedGrants.Count);
        Assert.All(addedGrants, grant => Assert.Equal((int)RoleCode.SuperAdmin, grant.RoleId));
        var existingAfter = await db.RolePermissions.Where(row => row.PermissionId <= 28).Select(row => new { row.RoleId, row.PermissionId }).ToListAsync();
        Assert.Equal(oldIds.OrderBy(row => row.RoleId).ThenBy(row => row.PermissionId), existingAfter.OrderBy(row => row.RoleId).ThenBy(row => row.PermissionId));
        Assert.False(db.Database.HasPendingModelChanges());
    }

}
