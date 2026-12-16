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

namespace ECafe.Application.Services.RestaurantCampaigns;

public sealed class RestaurantCampaignAccess(IRestaurantRepository restaurants, IUserRepository users,
    IUserRefreshTokenRepository sessions, IBaseRepository<RolePermission> permissions, IHttpContextAccessor http,
    TimeProvider clock) : IRestaurantCampaignAccess
{
    public async Task<int> RequireManagerAsync(int restaurantId, CancellationToken token)
    {
        var context = http.HttpContext;
        var user = context?.User;
        if (user?.Identity?.IsAuthenticated != true ||
            !int.TryParse(user.FindFirstValue(AuthenticationClaimTypes.UserId), out var id) || id <= 0 ||
            !int.TryParse(user.FindFirstValue(AuthenticationClaimTypes.SessionVersion), out var version) ||
            !int.TryParse(user.FindFirstValue(ClaimTypes.Role), out var globalRole) ||
            user.FindFirstValue(AuthenticationClaimTypes.SessionId) is not { Length: > 0 } device)
            throw new UnauthorizedException(ErrorCode.SessionInvalid);
        if (!await users.Query(row => row.Id == id && row.IsActive && row.SessionVersion == version && row.RoleId == globalRole).AnyAsync(token) ||
            !await sessions.HasActiveUserSessionAsync(id, device, clock.GetUtcNow().UtcDateTime))
            throw new UnauthorizedException(ErrorCode.SessionInvalid);
        if (restaurantId <= 0 || context!.Request.Headers[RequestHeaderNames.ActiveRestaurantId] != restaurantId.ToString(CultureInfo.InvariantCulture) ||
            context.Request.Headers[RequestHeaderNames.ActiveRoleId] != ((int)RoleCode.Manager).ToString(CultureInfo.InvariantCulture) ||
            !await users.Query(row => row.Id == id && row.UserRestaurants.Any(assignment => assignment.RestaurantId == restaurantId &&
                assignment.IsActive && assignment.RoleId == (int)RoleCode.Manager)).AnyAsync(token) ||
            !await permissions.Query(row => row.RoleId == (int)RoleCode.Manager && row.PermissionId == (int)PermissionCode.EditRestaurantInfo).AnyAsync(token) ||
            !await Eligible().AnyAsync(row => row.Id == restaurantId, token))
            throw new ForbiddenException(ErrorCode.AccessDenied);
        return id;
    }

    public async Task RequirePublicAsync(int restaurantId, CancellationToken token)
    {
        if (restaurantId <= 0 || !await Eligible().AnyAsync(row => row.Id == restaurantId, token))
            throw new NotFoundException(ErrorCode.RestaurantNotFound);
    }

    /// <summary>İctimai profilin mövcud aktiv restoran və aktiv müqavilə sərhədini eynilə tətbiq edir.</summary>
    private IQueryable<Domain.Entities.Restaurant> Eligible()
    {
        var status = StatusIds.Contract(ContractStatus.Active);
        return restaurants.Query(row => row.IsActive && row.Contracts.Any(contract => contract.StatusId == status));
    }
}
