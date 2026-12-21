using System.Security.Claims;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Feedback;
using ECafe.Application.Repositories.User;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Domain.Exceptions;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Feedback;

public sealed class CustomerFeedbackAccess(IUserRepository users, IUserRefreshTokenRepository sessions,
    IEnumerable<IFeedbackAudienceAccessPolicy> policies, IHttpContextAccessor http, TimeProvider clock)
{
    /// <summary>Hər oxuma/yazıda real hesabı, cihazı, sessiyanı və seçilmiş faktiki rolu bazadan yoxlayır.</summary>
    public async Task<int> RequireAsync(FeedbackScope scope, CancellationToken token)
    {
        var context = http.HttpContext;
        var principal = context?.User;
        if (principal?.Identity?.IsAuthenticated != true ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.UserId), out var actor) || actor <= 0 ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.SessionVersion), out var version) ||
            !int.TryParse(principal.FindFirstValue(ClaimTypes.Role), out var globalRole) ||
            principal.FindFirstValue(AuthenticationClaimTypes.SessionId) is not { Length: > 0 } device ||
            !await users.Query(row => row.Id == actor && row.IsActive && row.RoleId == globalRole && row.SessionVersion == version).AnyAsync(token) ||
            !await sessions.HasActiveUserSessionAsync(actor, device, clock.GetUtcNow().UtcDateTime))
            throw new UnauthorizedException(ErrorCode.SessionInvalid);
        var selectedRole = context!.Request.Headers[RequestHeaderNames.ActiveRoleId].ToString();
        var selectedRestaurant = context.Request.Headers[RequestHeaderNames.ActiveRestaurantId].ToString();
        var actorContext = new FeedbackActorContext(actor, globalRole, selectedRole, selectedRestaurant);
        var policy = policies.SingleOrDefault(value => value.Supports(scope.Audience));
        if (policy == null || !await policy.IsAllowedAsync(scope, actorContext, token))
            throw new ForbiddenException(ErrorCode.AccessDenied);
        return actor;
    }
}
