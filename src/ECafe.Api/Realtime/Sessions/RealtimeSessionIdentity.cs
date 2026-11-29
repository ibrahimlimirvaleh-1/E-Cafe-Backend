using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ECafe.Shared.Security;

namespace ECafe.Api.Realtime.Sessions;

public sealed record RealtimeSessionIdentity(int UserId, int SessionVersion, string SessionId, DateTimeOffset ExpiresAt)
{
    /// <summary>Yalnız serverin təsdiqlədiyi JWT claim-lərini oxuyur; natamam, daşan və cihazsız kimliyi hub-a qəbul etmir.</summary>
    public static RealtimeSessionIdentity? Read(ClaimsPrincipal? principal)
    {
        if (principal?.Identity?.IsAuthenticated != true ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.UserId), NumberStyles.None, CultureInfo.InvariantCulture, out var userId) || userId <= 0 ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.SessionVersion), NumberStyles.None, CultureInfo.InvariantCulture, out var version) ||
            !long.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Exp), NumberStyles.None, CultureInfo.InvariantCulture, out var expiration) ||
            expiration > DateTimeOffset.MaxValue.ToUnixTimeSeconds()) return null;

        var sessionId = principal.FindFirstValue(AuthenticationClaimTypes.SessionId);
        return string.IsNullOrWhiteSpace(sessionId) || sessionId.Length > 64
            ? null : new(userId, version, sessionId, DateTimeOffset.FromUnixTimeSeconds(expiration));
    }
}
