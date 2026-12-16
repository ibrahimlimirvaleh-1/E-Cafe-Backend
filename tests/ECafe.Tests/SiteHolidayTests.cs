using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.SiteAppearance;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ECafe.Tests;

public sealed class SiteHolidayTests
{
    /// <summary>Təsdiqlənmiş qapalı kataloqu hər mövzu üçün eyni server testindən keçirir.</summary>
    public static IEnumerable<object[]> Presets() => SiteHolidayPolicy.PresetKeys.Select(key => new object[] { key });

    [Fact]
    public async Task DefaultReadsAreOffAndDoNotCreateOrActivateAConfiguration()
    {
        await using var f = new SiteHolidayFixture();
        await f.SeedAsync();
        var admin = await f.Service.GetAdminAsync(default);
        Assert.False(admin.Enabled);
        Assert.Null(admin.PresetKey);
        Assert.Equal(0, admin.Revision);
        Assert.Null(admin.UpdatedAt);
        Assert.Equal(16, admin.PresetKeys.Count);
        Assert.Equal(16, admin.PresetKeys.Distinct().Count());
        Assert.Equal(new(false, null, 0, "current"), await f.Service.GetPublicAsync(default));
        Assert.Empty(await f.Db.SiteHolidaySettings.ToListAsync());
        Assert.Empty(await f.Db.AuditLogs.ToListAsync());
    }

    [Theory]
    [MemberData(nameof(Presets))]
    public async Task EveryApprovedPresetPersistsExplicitSaveDisableAndDoesNotTriggerOtherBusiness(string key)
    {
        await using var f = new SiteHolidayFixture();
        await f.SeedAsync();
        var saved = await f.Service.SaveAsync(new(true, key, 0), default);
        Assert.True(saved.Enabled);
        Assert.Equal(key, saved.PresetKey);
        Assert.Equal(1, saved.Revision);
        Assert.Equal(new(true, key, 1, "current"), await f.Service.GetPublicAsync(default));
        var repeated = await f.Service.SaveAsync(new(true, key, 1), default);
        Assert.Equal(1, repeated.Revision);
        Assert.Single(await f.Db.AuditLogs.ToListAsync());
        var off = await f.Service.SaveAsync(new(false, key, 1), default);
        Assert.False(off.Enabled);
        Assert.Equal(key, off.PresetKey);
        Assert.Equal(2, off.Revision);
        Assert.Equal(new(false, null, 2, "current"), await f.Service.GetPublicAsync(default));
        Assert.Equal(2, (await f.Service.GetAdminAsync(default)).Revision);
        Assert.Empty(await f.Db.Orders.ToListAsync());
        Assert.Empty(await f.Db.Reservations.ToListAsync());
        Assert.Empty(await f.Db.Payments.ToListAsync());
        Assert.Empty(await f.Db.Notifications.ToListAsync());
        Assert.Empty(await f.Db.OutboxEvents.ToListAsync());
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(true, "")]
    [InlineData(false, "")]
    [InlineData(true, "NEWYEAR")]
    [InlineData(false, "newyear ")]
    [InlineData(true, "<script>alert(1)</script>")]
    [InlineData(false, "https://example.test/remote.js")]
    [InlineData(true, "mourning")]
    public async Task UnknownOrExecutableInputsAreRejectedEvenWhenDisabled(bool enabled, string? key)
    {
        await using var f = new SiteHolidayFixture();
        await f.SeedAsync();
        var error = await Assert.ThrowsAsync<BadRequestException>(() => f.Service.SaveAsync(new(enabled, key, 0), default));
        Assert.Equal(ErrorCode.SiteHolidayInvalid, error.Code);
        Assert.Empty(await f.Db.SiteHolidaySettings.ToListAsync());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public async Task NonPlatformAdminCannotGainGlobalAccessWithForgedRoleHeader(int role)
    {
        await using var f = new SiteHolidayFixture();
        await f.SeedAsync(role);
        f.SetPrincipal(role, "1");
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.GetAdminAsync(default));
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.SaveAsync(new(true, "qurban", 0), default));
        Assert.Empty(await f.Db.SiteHolidaySettings.ToListAsync());
    }

    [Theory]
    [InlineData("inactive")]
    [InlineData("revoked")]
    [InlineData("version")]
    [InlineData("changed-global-role")]
    public async Task ExpiredAuthorizationCannotReadOrWriteAdminConfiguration(string change)
    {
        await using var f = new SiteHolidayFixture();
        await f.SeedAsync();
        if (change == "inactive") (await f.Db.Users.SingleAsync()).IsActive = false;
        if (change == "revoked") (await f.Db.UserRefreshTokens.SingleAsync()).RevokedAt = f.Clock.GetUtcNow().UtcDateTime;
        if (change == "version") (await f.Db.Users.SingleAsync()).SessionVersion++;
        if (change == "changed-global-role") (await f.Db.Users.SingleAsync()).RoleId = (int)RoleCode.Owner;
        await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedException>(() => f.Service.GetAdminAsync(default));
        await Assert.ThrowsAsync<UnauthorizedException>(() => f.Service.SaveAsync(new(true, "qurban", 0), default));
    }

    [Fact]
    public async Task AdminInSelectedManagerProfileIsDeniedAndStaleRevisionNeverOverwritesSavedSetting()
    {
        await using var f = new SiteHolidayFixture();
        await f.SeedAsync();
        f.SetPrincipal(1, "3");
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.GetAdminAsync(default));
        f.SetPrincipal();
        await f.Service.SaveAsync(new(true, "qurban", 0), default);
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.SaveAsync(new(false, null, 0), default));
        Assert.Equal(ErrorCode.SiteHolidayChanged, error.Code);
        Assert.Equal("qurban", (await f.Service.GetAdminAsync(default)).PresetKey);
        Assert.Single(await f.Db.AuditLogs.ToListAsync());
        Assert.Equal(new(true, "qurban", 1, "current"), await f.Service.GetPublicAsync(default));
    }
    [Theory]
    [InlineData("removed")]
    [InlineData("deleted-grant")]
    [InlineData("deleted-permission")]
    public async Task DirectServiceCallsCannotBypassARevokedPermission(string change)
    {
        await using var f = new SiteHolidayFixture();
        await f.SeedAsync();
        var grant = await f.Db.RolePermissions.SingleAsync(row => row.RoleId == (int)RoleCode.SuperAdmin && row.PermissionId == (int)PermissionCode.ManageSiteAppearance);
        if (change == "removed") f.Db.RolePermissions.Remove(grant);
        if (change == "deleted-grant") grant.IsDeleted = true;
        if (change == "deleted-permission") (await f.Db.Permissions.SingleAsync(row => row.Id == (int)PermissionCode.ManageSiteAppearance)).IsDeleted = true;
        await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.GetAdminAsync(default));
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.SaveAsync(new(true, "qurban", 0), default));
        Assert.Empty(await f.Db.SiteHolidaySettings.ToListAsync());
        Assert.Empty(await f.Db.AuditLogs.ToListAsync());
    }

}
