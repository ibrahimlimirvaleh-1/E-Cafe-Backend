using System.Globalization;
using System.Security.Claims;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repositories.User;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Reservation.Concrete;

public sealed class ReservationSelectionAccess(IUserRepository users, IUserRefreshTokenRepository sessions,
    IBaseRepository<RolePermission> permissions, IRestaurantRepository restaurants, IHttpContextAccessor http, TimeProvider clock)
{
    /// <summary>JWT-den elave canli hesab/cihaz/versiya ve secilmis faktiki restoran rolunu yoxlayir; menecere write vermir.</summary>
    public async Task<int> RequireAsync(int? restaurantId, CancellationToken token)
    {
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.UserId), out var actor) || actor <= 0 ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.SessionVersion), out var version) ||
            !int.TryParse(principal.FindFirstValue(ClaimTypes.Role), out var role) ||
            principal.FindFirstValue(AuthenticationClaimTypes.SessionId) is not { Length: > 0 } device)
            throw new UnauthorizedException(ErrorCode.SessionInvalid);
        var query = users.Query(user => user.Id == actor && user.IsActive && user.SessionVersion == version && user.RoleId == role);
        if (restaurantId.HasValue)
        {
            var headers = http.HttpContext!.Request.Headers;
            if (!int.TryParse(headers[RequestHeaderNames.ActiveRoleId], out var selectedRole) ||
                selectedRole is not ((int)RoleCode.Manager) and not ((int)RoleCode.Owner) ||
                headers[RequestHeaderNames.ActiveRestaurantId] != restaurantId.Value.ToString(CultureInfo.InvariantCulture) ||
                !await permissions.Query(row => row.RoleId == selectedRole && row.PermissionId == (int)PermissionCode.ManageReservations).AnyAsync(token))
                throw new ForbiddenException(ErrorCode.AccessDenied);
            query = query.Where(user => user.UserRestaurants.Any(row => row.RestaurantId == restaurantId && row.IsActive && row.RoleId == selectedRole));
        }
        else
        {
            var selectedRole = http.HttpContext!.Request.Headers[RequestHeaderNames.ActiveRoleId].ToString();
            if (role != (int)RoleCode.Customer || !string.IsNullOrEmpty(selectedRole) &&
                selectedRole != ((int)RoleCode.Customer).ToString(CultureInfo.InvariantCulture))
                throw new ForbiddenException(ErrorCode.AccessDenied);
        }
        if (!await query.AnyAsync(token) || !await sessions.HasActiveUserSessionAsync(actor, device, clock.GetUtcNow().UtcDateTime))
            throw new ForbiddenException(ErrorCode.AccessDenied);
        return actor;
    }

    /// <summary>Yazi zamani hesab deaktivlesmesi ile eyni user kilidini alir ve sessiyani yeniden yoxlayir.</summary>
    public async Task LockCustomerAsync(CancellationToken token)
    {
        var actor = await RequireAsync(null, token);
        await sessions.AcquireUserLockAsync(actor);
        await RequireAsync(null, token);
    }

    /// <summary>Yazı üçün qiymətli müqavilənin bitmə anını istisna edir; əvvəlki seçimin oxunması dəyişmir.</summary>
    public Task<bool> RestaurantAvailableAsync(int restaurantId, CancellationToken token)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return restaurants.Query(row => row.Id == restaurantId && row.IsActive && row.Contracts.Any(contract => !contract.IsDeleted &&
            contract.StatusId == StatusIds.Contract(ContractStatus.Active) && (contract.EndDate == null ||
                contract.EndDate > now || (contract.PackageFee == null && contract.EndDate == now)))).AnyAsync(token);
    }
}
