using System.Security.Claims;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services.Auth.Concrete;
using ECafe.Domain.Exceptions;
using ECafe.Shared.Security;
using Microsoft.Extensions.Options;
using ApiRoutes = ECafe.Application.Routes.Routes;

namespace ECafe.Api.Middlewares;

public sealed class AdminMfaMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IMfaService mfa, IOptions<MfaOptions> options)
    {
        if (options.Value.RequireForSuperAdmins && context.User.Identity?.IsAuthenticated == true
            && context.User.IsInRole("1") && !IsEnrollmentOrAuthPath(context.Request.Path))
        {
            var id = context.User.FindFirstValue(AuthenticationClaimTypes.UserId);
            var sessionId = context.User.FindFirstValue(AuthenticationClaimTypes.SessionId);
            if (!int.TryParse(id, out var userId) || string.IsNullOrEmpty(sessionId)
                || !await mfa.IsSessionVerifiedAsync(userId, sessionId, context.RequestAborted))
                throw new UnauthorizedException(ErrorCode.SessionInvalid);
        }
        await next(context);
    }

    /// <summary>Yalniz deqiq enrollment ve auth yollarini aciq saxlayir; biznes API ve SignalR ucun istisna yoxdur.</summary>
    private static bool IsEnrollmentOrAuthPath(PathString path)
        => new[] { ApiRoutes.Mfa.Status, ApiRoutes.Mfa.Enrollment, ApiRoutes.Mfa.ConfirmEnrollment,
                ApiRoutes.Mfa.Verify, ApiRoutes.Auth.Login, ApiRoutes.Auth.Refresh, ApiRoutes.Auth.Logout,
                ApiRoutes.MobileAuth.Login, ApiRoutes.MobileAuth.Refresh, ApiRoutes.MobileAuth.Logout }
            .Any(route => path.Equals("/" + route, StringComparison.OrdinalIgnoreCase));
}
