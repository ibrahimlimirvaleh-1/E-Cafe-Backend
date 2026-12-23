using System.Globalization;
using System.Security.Claims;
using ECafe.Application.Common.Exceptions;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Payments.Concrete;

public sealed partial class ManualSettlementManager
{
    /// <summary>Canlı cihaz sessiyasını, seçilmiş restoran profilini, faktiki rol/icazəni və məsul ofisiantı hər dəfə yoxlayır.</summary>
    private async Task RequireAccessAsync(TableSession session, CancellationToken token)
    {
        var principal = HttpContextAccessor.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.SessionVersion), out var version) ||
            principal.FindFirstValue(AuthenticationClaimTypes.SessionId) is not { Length: > 0 } device ||
            !await users.Query(user => user.Id == GetCurrentUserId() && user.IsActive &&
                user.RoleId == GetCurrentRoleId() && user.SessionVersion == version).AnyAsync(token) ||
            !await authSessions.HasActiveUserSessionAsync(GetCurrentUserId(), device, clock.GetUtcNow().UtcDateTime))
            throw new UnauthorizedException(ErrorCode.SessionInvalid);
        var headers = HttpContextAccessor.HttpContext!.Request.Headers;
        var selected = headers[RequestHeaderNames.ActiveRoleId].ToString();
        if (GetCurrentRoleId() == (int)RoleCode.SuperAdmin ||
            headers[RequestHeaderNames.ActiveRestaurantId].ToString() != session.RestaurantId.ToString(CultureInfo.InvariantCulture) ||
            selected is not ("3" or "4") ||
            !session.Restaurant.IsActive || session.IsDeleted)
            throw new ForbiddenException(ErrorCode.AccessDenied);
        var role = int.Parse(selected, CultureInfo.InvariantCulture);
        if (await assignments.GetActiveRoleIdAsync(GetCurrentUserId(), session.RestaurantId) != role ||
            role == (int)RoleCode.Waiter && session.WaiterUserId != GetCurrentUserId() ||
            !await permissions.Query(row => row.RoleId == role && row.PermissionId == (int)PermissionCode.ManagePayments &&
                !row.Permission.IsDeleted).AnyAsync(token))
            throw new ForbiddenException(ErrorCode.AccessDenied);
    }
}
