using System.Security.Claims;
using System.Text.Encodings.Web;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ECafe.Tests;

internal sealed class RestaurantReviewTestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <summary>Yalnız lokal TestServer test actor header-lərini claim edir; production JWT/cookie və canlı hesaba toxunmur.</summary>
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("X-Test-Review-User", out var actor)) return Task.FromResult(AuthenticateResult.NoResult());
        var role = Request.Headers["X-Test-Review-Role"].ToString();
        var identity = new ClaimsIdentity([new(AuthenticationClaimTypes.UserId, actor.ToString()), new(ClaimTypes.Role, role),
            new(AuthenticationClaimTypes.SessionVersion, "1"), new(AuthenticationClaimTypes.SessionId, "review-" + actor)], Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}
