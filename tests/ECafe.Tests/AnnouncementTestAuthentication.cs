using System.Security.Claims;
using System.Text.Encodings.Web;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ECafe.Tests;

internal sealed class AnnouncementTestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <summary>Yalnız lokal HTTP sınağının aktorunu seçir; xidmət DB hesabını və cihaz sessiyasını ayrıca yoxlayır.</summary>
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var role = Request.Headers["X-Test-Announcement-Role"].ToString();
        if (role.Length == 0) return Task.FromResult(AuthenticateResult.NoResult());
        var identity = new ClaimsIdentity([new(AuthenticationClaimTypes.UserId, "1001"), new(ClaimTypes.Role, role),
            new(AuthenticationClaimTypes.SessionVersion, "0"), new(AuthenticationClaimTypes.SessionId, "native-test-device")], Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}
