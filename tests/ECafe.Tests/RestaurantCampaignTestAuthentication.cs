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
        var actor = Request.Headers["X-Test-Campaign-Actor"].ToString();
        if (actor is not ("manager" or "customer")) return Task.FromResult(AuthenticateResult.NoResult());
        var customer = actor == "customer";
        var identity = new ClaimsIdentity([
            new(AuthenticationClaimTypes.UserId, customer ? "101" : RestaurantCampaignFixture.UserId.ToString()), new(ClaimTypes.Role, customer ? "5" : "3"),
            new(AuthenticationClaimTypes.SessionVersion, "1"), new(AuthenticationClaimTypes.SessionId, customer ? "customer-test" : "campaign-test")], Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}
