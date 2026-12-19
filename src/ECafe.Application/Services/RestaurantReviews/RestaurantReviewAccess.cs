using System.Globalization;
using System.Security.Claims;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.Repositories.User;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Services.Reservation.Concrete;
using ECafe.Application.Services.RestaurantCampaigns;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.RestaurantReviews;

public sealed class RestaurantReviewAccess(ReservationSelectionAccess customers, IRestaurantCampaignAccess restaurants,
    IUserRepository users, IUserRefreshTokenRepository sessions, IBaseRepository<RolePermission> permissions,
    IHttpContextAccessor http, TimeProvider clock)
{
    public const string Customer = "customer";
    public const string Manager = "manager";
    public const string Admin = "admin";
    public const string Reaction = "reaction";

    /// <summary>İctimai profil, öz müştəri və faktiki restoran meneceri sərhədlərini mövcud canlı yoxlamalara ötürür.</summary>
    public async Task<int> RequireAsync(string audience, int restaurantId, CancellationToken token)
        => audience switch
        {
            Customer => await customers.RequireAsync(null, token),
            Manager => await restaurants.RequireManagerAsync(restaurantId, token),
            Admin => await RequireAdminAsync(token),
            Reaction => (await RequireLiveActorAsync(token)).Id,
            _ => throw new ForbiddenException(ErrorCode.AccessDenied)
        };

    /// <summary>Rəylər üçün restoranın eyni aktiv public profil sərhədini saxlayır.</summary>
    public Task RequirePublicAsync(int restaurantId, CancellationToken token) => restaurants.RequirePublicAsync(restaurantId, token);

    /// <summary>Tarixi şəxsi baxışı itirmədən yeni ictimai interaction üçün mövcud profilin əlçatanlığını bildirir.</summary>
    public async Task<bool> CanInteractAsync(int restaurantId, CancellationToken token)
    {
        try { await RequirePublicAsync(restaurantId, token); return true; }
        catch (NotFoundException) { return false; }
    }

    /// <summary>Bəyənmə üçün seçilmiş profildən asılı olmadan hesabı, qlobal rolu və canlı sessiyanı yoxlayır.</summary>
    internal async Task<(int Id, int RoleId)> RequireLiveActorAsync(CancellationToken token)
    {
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.UserId), out var actor) || actor <= 0 ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.SessionVersion), out var version) ||
            !int.TryParse(principal.FindFirstValue(ClaimTypes.Role), out var role) ||
            principal.FindFirstValue(AuthenticationClaimTypes.SessionId) is not { Length: > 0 } device ||
            !await users.Query(row => row.Id == actor && row.IsActive && row.SessionVersion == version && row.RoleId == role).AnyAsync(token) ||
            !await sessions.HasActiveUserSessionAsync(actor, device, clock.GetUtcNow().UtcDateTime))
            throw new UnauthorizedException(ErrorCode.SessionInvalid);
        return (actor, role);
    }

    /// <summary>Aktiv restoran aidiyyətini profil başlıqlarından deyil, hesabın bazadakı təyinatlarından müəyyən edir.</summary>
    internal Task<bool> IsRestaurantMemberAsync(int actor, int restaurantId, CancellationToken token)
        => users.Query(user => user.Id == actor && user.UserRestaurants.Any(assignment =>
            assignment.RestaurantId == restaurantId && assignment.IsActive && !assignment.IsDeleted)).AnyAsync(token);

    /// <summary>Yalnız canlı qlobal platforma admini və ona ayrıca verilmiş moderasiya hüququ qərar verə bilər.</summary>
    private async Task<int> RequireAdminAsync(CancellationToken token)
    {
        var (actor, role) = await RequireLiveActorAsync(token);
        var selected = http.HttpContext!.Request.Headers[RequestHeaderNames.ActiveRoleId].ToString();
        if (role != (int)RoleCode.SuperAdmin || selected.Length > 0 && selected != role.ToString(CultureInfo.InvariantCulture) ||
            !await permissions.Query(row => row.RoleId == role && row.PermissionId == (int)PermissionCode.ModerateRestaurantReviews &&
                !row.Permission.IsDeleted).AnyAsync(token))
            throw new ForbiddenException(ErrorCode.AccessDenied);
        return actor;
    }
}
