using ECafe.Domain.Enums;
using System.Security.Claims;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repositories;
using ECafe.Application.Services.SiteAppearance;
using ECafe.Domain.Entities;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace ECafe.Tests;

internal sealed class SiteHolidayFixture : IAsyncDisposable
{
    internal const int UserId = 7201;
    internal ECafeDbContext Db { get; }
    internal DefaultHttpContext Http { get; } = new();
    internal HolidayTestClock Clock { get; } = new(DateTimeOffset.UtcNow);
    internal SiteHolidayPublicCache Cache { get; }
    internal SiteHolidayManager Service { get; }

    /// <summary>İstehsal repository və session yoxlamalarını yalnız GUID-li yaddaş və ya ayrıca verilmiş PostgreSQL test DB-yə bağlayır.</summary>
    internal SiteHolidayFixture(ECafeDbContext? db = null, SiteHolidayPublicCache? cache = null)
    {
        Db = db ?? new(new DbContextOptionsBuilder<ECafeDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        SetPrincipal();
        Cache = cache ?? new(Clock);
        Service = CreateService(new HttpContextAccessor { HttpContext = Http });
    }

    /// <summary>HTTP sınağı üçün real request context-i qəbul edir; servis və persistence saxtalaşdırılmır.</summary>
    internal SiteHolidayManager CreateService(IHttpContextAccessor accessor, ISiteHolidaySettingRepository? repository = null)
    {
        IUserRefreshTokenRepository sessions = new UserRefreshTokenRepository(Db);
        if (!Db.Database.IsRelational())
        {
            var real = sessions;
            var mock = new Mock<IUserRefreshTokenRepository>();
            mock.Setup(row => row.HasActiveUserSessionAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<DateTime>()))
                .Returns((int id, string device, DateTime now) => real.HasActiveUserSessionAsync(id, device, now));
            sessions = mock.Object;
        }
        return new(repository ?? new SiteHolidaySettingRepository(Db), new UserRepository(Db), sessions,
            new BaseRepository<RolePermission>(Db), new BaseRepository<AuditLog>(Db), new RestaurantCampaignTestTransactions(Db), accessor, Clock, Cache);
    }

    /// <summary>Sintetik qlobal adminin seçilmiş profilini qurur; role header təkbaşına DB səlahiyyəti yaratmır.</summary>
    internal void SetPrincipal(int globalRole = 1, string selectedRole = "1", string version = "1")
    {
        Http.User = new(new ClaimsIdentity([new(AuthenticationClaimTypes.UserId, UserId.ToString()), new(ClaimTypes.Role, globalRole.ToString()),
            new(AuthenticationClaimTypes.SessionVersion, version), new(AuthenticationClaimTypes.SessionId, "holiday-test")], "test"));
        Http.Request.Headers[RequestHeaderNames.ActiveRoleId] = selectedRole;
    }

    /// <summary>Demo ayarını aktivləşdirmədən yalnız test administratoru və cihaz sessiyası yaradır.</summary>
    internal async Task SeedAsync(int role = 1)
    {
        if (!await Db.Permissions.AnyAsync(row => row.Id == (int)PermissionCode.ManageSiteAppearance))
            Db.Permissions.Add(new Permission { Id = (int)PermissionCode.ManageSiteAppearance, Name = nameof(PermissionCode.ManageSiteAppearance) });
        if (!await Db.RolePermissions.AnyAsync(row => row.RoleId == (int)RoleCode.SuperAdmin && row.PermissionId == (int)PermissionCode.ManageSiteAppearance))
            Db.RolePermissions.Add(new RolePermission { RoleId = (int)RoleCode.SuperAdmin, PermissionId = (int)PermissionCode.ManageSiteAppearance });
        Db.Users.Add(new User { Id = UserId, Name = "Holiday", Surname = "Test", Email = "holiday@example.test", Phone = "holiday-test",
            Password = "synthetic", RoleId = role, IsActive = true, SessionVersion = 1 });
        Db.UserRefreshTokens.Add(new UserRefreshToken { UserId = UserId, SessionId = "holiday-test", TokenHash = "holiday-synthetic-hash",
            ExpiresAt = Clock.GetUtcNow().UtcDateTime.AddDays(1) });
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
    }

    public ValueTask DisposeAsync() => Db.DisposeAsync();
}
