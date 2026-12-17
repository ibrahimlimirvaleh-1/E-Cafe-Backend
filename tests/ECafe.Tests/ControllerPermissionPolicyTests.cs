using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Caching.Memory;
using System.Reflection;
using System.Security.Claims;
using ECafe.Api.Controllers;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Redis;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class ControllerPermissionPolicyTests
{
    [Theory]
    [InlineData(typeof(SiteAppearanceController), nameof(SiteAppearanceController.Get), PermissionCode.ManageSiteAppearance)]
    [InlineData(typeof(SiteAppearanceController), nameof(SiteAppearanceController.Save), PermissionCode.ManageSiteAppearance)]
    [InlineData(typeof(LocalizationAdminController), nameof(LocalizationAdminController.GetDraft), PermissionCode.ManageTranslations)]
    [InlineData(typeof(AdminProductAnnouncementController), nameof(AdminProductAnnouncementController.Create), PermissionCode.ManageProductAnnouncements)]
    [InlineData(typeof(MobileAppController), nameof(MobileAppController.GetRestaurantModule), PermissionCode.ManageMobileApp)]
    [InlineData(typeof(MobileAppController), nameof(MobileAppController.UpdateRestaurantModule), PermissionCode.ManageMobileApp)]
    [InlineData(typeof(MobileAppController), nameof(MobileAppController.GetPublication), PermissionCode.ManageMobileApp)]
    [InlineData(typeof(MobileAppController), nameof(MobileAppController.UpdatePublication), PermissionCode.ManageMobileApp)]
    [InlineData(typeof(AdminRestaurantReviewController), nameof(AdminRestaurantReviewController.Page), PermissionCode.ModerateRestaurantReviews)]
    [InlineData(typeof(AdminRestaurantReviewController), nameof(AdminRestaurantReviewController.Moderate), PermissionCode.ModerateRestaurantReviews)]
    public async Task PlatformBusinessEndpointsRequireBothActualAudienceAndFreshPermission(Type controller, string action, PermissionCode permission)
    {
        await using var db = new ECafeDbContext(new DbContextOptionsBuilder<ECafeDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await db.Database.EnsureCreatedAsync();
        var http = new DefaultHttpContext();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization();
        services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = http });
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
        services.AddSingleton(Mock.Of<IUserRestaurantAccessCache>());
        services.AddSingleton<IPermissionCacheService>(new PermissionCacheService(
            new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())), db, NullLogger<PermissionCacheService>.Instance));
        using var provider = services.BuildServiceProvider();
        var attributes = controller.GetCustomAttributes<AuthorizeAttribute>().Concat(controller.GetMethod(action)!.GetCustomAttributes<AuthorizeAttribute>()).ToArray();
        Assert.Contains(attributes, attribute => attribute is RequireRoleAttribute && attribute.Roles == "1");
        Assert.Contains(attributes, attribute => attribute is HasPermissionAttribute && attribute.Policy == $"Permission:{(int)permission}");
        var policy = await AuthorizationPolicy.CombineAsync(provider.GetRequiredService<IAuthorizationPolicyProvider>(), attributes);
        var authorization = provider.GetRequiredService<IAuthorizationService>();
        for (var role = 1; role <= 6; role++)
        {
            http.User = Principal(role);
            Assert.Equal(role == (int)RoleCode.SuperAdmin, (await authorization.AuthorizeAsync(http.User, http, policy!)).Succeeded);
        }
        var grant = await db.RolePermissions.SingleAsync(row => row.RoleId == (int)RoleCode.SuperAdmin && row.PermissionId == (int)permission);
        db.RolePermissions.Remove(grant);
        await db.SaveChangesAsync();
        http.User = Principal((int)RoleCode.SuperAdmin);
        Assert.False((await authorization.AuthorizeAsync(http.User, http, policy!)).Succeeded);
        db.RolePermissions.Add(new RolePermission { RoleId = (int)RoleCode.Owner, PermissionId = (int)permission });
        await db.SaveChangesAsync();
        http.User = Principal((int)RoleCode.Owner);
        Assert.False((await authorization.AuthorizeAsync(http.User, http, policy!)).Succeeded);
    }

    [Fact]
    public void ControllerRoleGuardsUseTheCentralAttributeAndMfaBootstrapDoesNotDependOnBusinessPermissions()
    {
        var controllers = typeof(BaseController).Assembly.GetTypes().Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(BaseController)));
        foreach (var type in controllers)
        {
            var attributes = type.GetCustomAttributes<AuthorizeAttribute>().Concat(type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).SelectMany(method => method.GetCustomAttributes<AuthorizeAttribute>()));
            Assert.All(attributes.Where(attribute => !string.IsNullOrEmpty(attribute.Roles)), attribute => Assert.IsType<RequireRoleAttribute>(attribute));
        }
        Assert.Equal("1", typeof(MfaController).GetCustomAttribute<RequireRoleAttribute>()!.Roles);
        Assert.Empty(typeof(MfaController).GetCustomAttributes<HasPermissionAttribute>());
        Assert.Equal("5", typeof(CustomerAccountDeletionController).GetCustomAttribute<RequireRoleAttribute>()!.Roles);
        Assert.Equal("5", typeof(CustomerOrderController).GetCustomAttribute<RequireRoleAttribute>()!.Roles);
        Assert.Equal("5", typeof(CustomerRestaurantReviewController).GetCustomAttribute<RequireRoleAttribute>()!.Roles);
    }

    [Theory]
    [InlineData(PermissionCode.ManageSiteAppearance, 29)]
    [InlineData(PermissionCode.ManageTranslations, 30)]
    [InlineData(PermissionCode.ManageProductAnnouncements, 31)]
    [InlineData(PermissionCode.ManageMobileApp, 32)]
    [InlineData(PermissionCode.ModerateRestaurantReviews, 33)]
    public void NewPlatformPermissionsHaveStableIdsAndOnlyThePlatformAdminDefaultGrant(PermissionCode permission, int id)
    {
        using var db = new ECafeDbContext(new DbContextOptionsBuilder<ECafeDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        Assert.Equal(id, (int)permission);
        var grants = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(RolePermission))!.GetSeedData().Where(row => (int)row[nameof(RolePermission.PermissionId)]! == id);
        Assert.Equal((int)RoleCode.SuperAdmin, (int)Assert.Single(grants)[nameof(RolePermission.RoleId)]!);
        Assert.Equal(28, (int)PermissionCode.SeatReservationGuest);
    }

    /// <summary>Yalnız policy sınağı üçün qlobal rol claim-i yaradır; canlı istifadəçi və sessiya yoxlaması ayrıca HTTP testlərində qalır.</summary>
    private static ClaimsPrincipal Principal(int role)
        => new(new ClaimsIdentity([new(ClaimTypes.Role, role.ToString())], "permission-policy-test"));
}
