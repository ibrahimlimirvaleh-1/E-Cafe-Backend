using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ECafe.Tests;

internal sealed class FeedbackTestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <summary>Yalnız testhost aktorlarını seçir; real backend onların hesab və sessiyasını təcrid DB-də yenə yoxlayır.</summary>
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!int.TryParse(Request.Headers["X-Test-Feedback-Actor"], out var actor) || actor is < 1001 or > 1008)
            return Task.FromResult(AuthenticateResult.NoResult());
        var role = actor switch { 1003 or 1004 => 3, 1005 => 1, 1006 => 2, 1007 => 4, 1008 => 6, _ => 5 };
        var identity = new ClaimsIdentity([new("userId", actor.ToString()), new(ClaimTypes.Role, role.ToString()),
            new("sessionVersion", "0"), new("sessionId", "native-test-device")], Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}
