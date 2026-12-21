using System.Globalization;
using System.Security.Claims;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.Repositories.User;
using ECafe.Application.Repositories.UserRestaurant;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.TablePanoramas;

public sealed class TablePanoramaAccess(IUserRepository users, IUserRefreshTokenRepository sessions,
    IUserRestaurantRepository assignments, IBaseRepository<RolePermission> permissions,
    IHttpContextAccessor http, TimeProvider clock) : ITablePanoramaAccess
{
    /// <summary>Yalnız canlı qlobal PlatformAdmin profilinə aktual panorama idarəetmə icazəsi ilə giriş verir.</summary>
    public async Task<int> RequireAdminAsync(CancellationToken token)
    {
        var actor = await CurrentAsync(token);
        var selected = http.HttpContext!.Request.Headers[RequestHeaderNames.ActiveRoleId].ToString();
        if (actor.Role != (int)RoleCode.SuperAdmin || selected.Length > 0 && selected != "1" ||
            !await HasPermissionAsync(RoleCode.SuperAdmin, PermissionCode.ManageTablePanoramas, token))
            throw new ForbiddenException(ErrorCode.AccessDenied);
        return actor.Id;
    }

    /// <summary>Menecerin seçilmiş real restoran profilini yoxlayır; Owner rolunun özünə və admin impersonation-a yeni hüquq vermir.</summary>
    public async Task RequireManagerAsync(int restaurantId, CancellationToken token)
    {
        var actor = await CurrentAsync(token);
        var context = http.HttpContext!;
        if (restaurantId <= 0 || actor.Role == (int)RoleCode.SuperAdmin ||
            context.Request.Headers[RequestHeaderNames.ActiveRoleId].ToString() != "3" ||
            context.Request.Headers[RequestHeaderNames.ActiveRestaurantId].ToString() != restaurantId.ToString(CultureInfo.InvariantCulture) ||
            await assignments.GetActiveRoleIdAsync(actor.Id, restaurantId) != (int)RoleCode.Manager ||
            !await HasPermissionAsync(RoleCode.Manager, PermissionCode.ViewRestaurantInfo, token))
            throw new ForbiddenException(ErrorCode.AccessDenied);
    }

    /// <summary>Hər çağırışda canlı hesab, cihaz sessiyası və token versiyasını bazadan yoxlayır.</summary>
    private async Task<(int Id, int Role)> CurrentAsync(CancellationToken token)
    {
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.UserId), out var id) || id <= 0 ||
            !int.TryParse(principal.FindFirstValue(ClaimTypes.Role), out var role) ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.SessionVersion), out var version) ||
            principal.FindFirstValue(AuthenticationClaimTypes.SessionId) is not { Length: > 0 } device ||
            !await users.Query(row => row.Id == id && row.IsActive && row.RoleId == role && row.SessionVersion == version).AnyAsync(token) ||
            !await sessions.HasActiveUserSessionAsync(id, device, clock.GetUtcNow().UtcDateTime))
            throw new UnauthorizedException(ErrorCode.SessionInvalid);
        return (id, role);
    }

    /// <summary>Claim əvəzinə silinməmiş faktiki rol icazəsini bazadan oxuyur.</summary>
    private Task<bool> HasPermissionAsync(RoleCode role, PermissionCode permission, CancellationToken token)
        => permissions.Query(row => row.RoleId == (int)role && row.PermissionId == (int)permission &&
            !row.Permission.IsDeleted).AnyAsync(token);
}
