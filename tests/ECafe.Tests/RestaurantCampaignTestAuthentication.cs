using System.Security.Claims;
using System.Text.Encodings.Web;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ECafe.Tests;

/// <summary>Kampaniya testlərinin izolyasiya edilmiş köməkçi resursunu təmin edir.</summary>
internal sealed class RestaurantCampaignTestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <summary>Sintetik HTTP aktorunu sabit sessiyaya bağlayır; real token və ya cookie yaratmır.</summary>
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Request.Headers["X-Test-Campaign-Actor"] != "manager") return Task.FromResult(AuthenticateResult.NoResult());
        var identity = new ClaimsIdentity([
            new(AuthenticationClaimTypes.UserId, RestaurantCampaignFixture.UserId.ToString()), new(ClaimTypes.Role, "3"),
            new(AuthenticationClaimTypes.SessionVersion, "1"), new(AuthenticationClaimTypes.SessionId, "campaign-test")], Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}
