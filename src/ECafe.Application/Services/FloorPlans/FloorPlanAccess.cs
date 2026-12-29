using System.Globalization;
using System.Security.Claims;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.Repositories.User;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repositories.UserRestaurant;
using ECafe.Application.Repository;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.FloorPlans;

public sealed class FloorPlanAccess(IUserRepository users, IUserRefreshTokenRepository sessions,
    IUserRestaurantRepository assignments, IBaseRepository<RolePermission> permissions, IHttpContextAccessor http,
    TimeProvider clock)
{
    /// <summary>Yalnız həqiqi qlobal platforma admininə restoran ayarını açır.</summary>
    public async Task<int> RequireAdminAsync(CancellationToken token)
    {
        var (id, role) = await ActorAsync(token);
        var selected = http.HttpContext!.Request.Headers[RequestHeaderNames.ActiveRoleId].ToString();
        if (role != RoleCode.SuperAdmin || selected.Length > 0 && selected != RoleId(RoleCode.SuperAdmin) ||
            !await HasPermissionAsync(RoleCode.SuperAdmin, PermissionCode.EditRestaurantInfo, token))
            throw new ForbiddenException(ErrorCode.AccessDenied);
        return id;
    }

    /// <summary>Canlı menecer təyinatını və oxuma/yazma icazəsini seçilmiş restoran üzrə yoxlayır.</summary>
    public async Task<int> RequireManagerAsync(int restaurantId, bool writing, CancellationToken token)
    {
        var (id, role) = await ActorAsync(token);
        var headers = http.HttpContext!.Request.Headers;
        var permission = writing ? PermissionCode.EditRestaurantInfo : PermissionCode.ViewRestaurantInfo;
        if (restaurantId <= 0 || role == RoleCode.SuperAdmin ||
            headers[RequestHeaderNames.ActiveRoleId].ToString() != RoleId(RoleCode.Manager) ||
            headers[RequestHeaderNames.ActiveRestaurantId].ToString() != restaurantId.ToString(CultureInfo.InvariantCulture) ||
            await assignments.GetActiveRoleIdAsync(id, restaurantId) != (int)RoleCode.Manager ||
            !await HasPermissionAsync(RoleCode.Manager, permission, token))
            throw new ForbiddenException(ErrorCode.AccessDenied);
        return id;
    }

    /// <summary>Təsdiqlənmiş menecer kontekstində redaktə imkanını UI üçün göstərir.</summary>
    public Task<bool> CanEditAsync(CancellationToken token)
        => HasPermissionAsync(RoleCode.Manager, PermissionCode.EditRestaurantInfo, token);

    /// <summary>Stale tokenlə canlı hesab və cihaz sessiyasının keçilməsinə imkan vermir.</summary>
    private async Task<(int Id, RoleCode Role)> ActorAsync(CancellationToken token)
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
        return (id, (RoleCode)role);
    }

    /// <summary>Aktual icazəni claim-dən deyil, bazadan oxuyur.</summary>
    private Task<bool> HasPermissionAsync(RoleCode role, PermissionCode permission, CancellationToken token)
        => permissions.Query(row => row.RoleId == (int)role && row.PermissionId == (int)permission &&
            !row.Permission.IsDeleted).AnyAsync(token);

    /// <summary>Profil başlığındakı rol identifikatoru üçün dəyişməz mətn verir.</summary>
    private static string RoleId(RoleCode role) => ((int)role).ToString(CultureInfo.InvariantCulture);
}
