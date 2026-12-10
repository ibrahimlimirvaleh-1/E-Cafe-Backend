using System.Globalization;
using System.Security.Claims;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.Repositories.User;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Services.Reservation.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Reservation.Concrete;

public sealed class ReservationProductOfferAccess(ReservationSelectionAccess selectionAccess, IUserRepository users,
    IUserRefreshTokenRepository sessions, IBaseRepository<RolePermission> permissions, IHttpContextAccessor http, TimeProvider clock)
{
    /// <summary>A customer/manager qaydasini saxlayir; ayrica waiter baxisi yalniz faktiki secilmis profili ile acilir.</summary>
    public async Task<int> RequireAsync(int? restaurantId, ReservationOfferAudience audience, CancellationToken token)
    {
        if (!Enum.IsDefined(audience) || (audience == ReservationOfferAudience.Customer) == restaurantId.HasValue)
            throw new ForbiddenException(ErrorCode.AccessDenied);
        if (audience == ReservationOfferAudience.Restaurant) return await selectionAccess.RequireAsync(restaurantId, token);
        if (audience == ReservationOfferAudience.Customer)
        {
            var selected = http.HttpContext?.Request.Headers[RequestHeaderNames.ActiveRoleId].ToString();
            if (!string.IsNullOrEmpty(selected) && selected != ((int)RoleCode.Customer).ToString(CultureInfo.InvariantCulture)) throw new ForbiddenException(ErrorCode.AccessDenied);
            return await selectionAccess.RequireAsync(null, token);
        }
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.UserId), out var actor) || actor <= 0 ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.SessionVersion), out var version) ||
            !int.TryParse(principal.FindFirstValue(ClaimTypes.Role), out var globalRole) ||
            principal.FindFirstValue(AuthenticationClaimTypes.SessionId) is not { Length: > 0 } device)
            throw new UnauthorizedException(ErrorCode.SessionInvalid);
        var headers = http.HttpContext!.Request.Headers;
        if (headers[RequestHeaderNames.ActiveRoleId] != ((int)RoleCode.Waiter).ToString(CultureInfo.InvariantCulture) ||
            headers[RequestHeaderNames.ActiveRestaurantId] != restaurantId!.Value.ToString(CultureInfo.InvariantCulture) ||
            !await permissions.Query(row => row.RoleId == (int)RoleCode.Waiter && row.PermissionId == (int)PermissionCode.RecordReservationArrival).AnyAsync(token) ||
            !await users.Query(user => user.Id == actor && user.IsActive && user.SessionVersion == version && user.RoleId == globalRole &&
                user.UserRestaurants.Any(row => row.IsActive && row.RestaurantId == restaurantId && row.RoleId == (int)RoleCode.Waiter)).AnyAsync(token) ||
            !await sessions.HasActiveUserSessionAsync(actor, device, clock.GetUtcNow().UtcDateTime))
            throw new ForbiddenException(ErrorCode.AccessDenied);
        return actor;
    }

    /// <summary>Mutasiya yalniz musteri ucundur; sessiya legvi ile eyni user row kilidinden sonra yeniden yoxlanir.</summary>
    public async Task LockCustomerAsync(CancellationToken token)
    {
        await RequireAsync(null, ReservationOfferAudience.Customer, token);
        await selectionAccess.LockCustomerAsync(token);
        await RequireAsync(null, ReservationOfferAudience.Customer, token);
    }
}
