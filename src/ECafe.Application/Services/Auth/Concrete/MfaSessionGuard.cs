using System.Security.Claims;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.Repositories.User;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using UserEntity = ECafe.Domain.Entities.User;

namespace ECafe.Application.Services.Auth.Concrete;

/// <summary>MFA ayarlari ucun cari principal ve DB sessiyasini yoxlayir; yazmir, kilid ve transaction idare etmir.</summary>
public sealed class MfaSessionGuard(IUserRepository users, IUserRefreshTokenRepository tokens,
    IHttpContextAccessor http, TimeProvider clock) : IMfaSessionGuard
{
    public int UserId => int.TryParse(http.HttpContext?.User.FindFirstValue(AuthenticationClaimTypes.UserId), out var id)
        && id > 0 ? id : throw new UnauthorizedException(ErrorCode.SessionInvalid);

    public string SessionId => http.HttpContext?.User.FindFirstValue(AuthenticationClaimTypes.SessionId)
        is { Length: > 0 and <= 64 } value ? value : throw new UnauthorizedException(ErrorCode.SessionInvalid);

    /// <summary>Gecikmis JWT, legv edilmis sessiya ve cari DB rolu yoxlanmadan admin ayarlarina giris vermir.</summary>
    public async Task<UserEntity> RequireCurrentAdminAsync(CancellationToken cancellationToken = default)
    {
        // Claim yoxlamasi LINQ-den kenarda qalir ki, EF SessionInvalid-i DB xetasi kimi ortmesin.
        var sessionId = SessionId;
        var user = await users.GetByIdWithAuthDetailsTrackedAsync(UserId);
        var version = http.HttpContext?.User.FindFirstValue(AuthenticationClaimTypes.SessionVersion);
        var now = Now();
        if (user == null || !user.IsActive || user.IsDeleted || !int.TryParse(version, out var parsed)
            || parsed != user.SessionVersion || !await tokens.Query(x => x.UserId == user.Id && x.SessionId == sessionId
                && x.RevokedAt == null && x.ExpiresAt > now).AnyAsync(cancellationToken))
            throw new UnauthorizedException(ErrorCode.SessionInvalid);
        if (user.RoleId != (int)RoleCode.SuperAdmin) throw new ForbiddenException(ErrorCode.AccessDenied);
        return user;
    }

    /// <summary>MFA tesdiqini frontend claim-i ve Redis yerine cari aktiv DB token ailesinden oxuyur.</summary>
    public Task<bool> IsVerifiedAsync(int userId, string sessionId, CancellationToken cancellationToken = default)
    {
        var now = Now();
        return tokens.Query(x => x.UserId == userId && x.SessionId == sessionId && x.MfaVerified
            && x.RevokedAt == null && x.ExpiresAt > now).AnyAsync(cancellationToken);
    }

    /// <summary>Berpa ile girilmis cihazin islenmemis icazesini qaytarir; muddeti uzatmir ve hec bir yazini saxlamir.</summary>
    public Task<UserRefreshToken?> FindRecoveryAuthorizationAsync(int userId, CancellationToken cancellationToken = default)
    {
        var sessionId = SessionId;
        var now = Now();
        return tokens.QueryTracked(x => x.UserId == userId && x.SessionId == sessionId && x.MfaVerified
            && x.RevokedAt == null && x.ExpiresAt > now && x.MfaRecoveryAuthorizationUsedAt == null
            && x.MfaRecoveryAuthorizationExpiresAt > now).SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>Adi, vaxti bitmis ve ya islenmis sessiya icazesini parolla yeniden acmaga imkan vermir.</summary>
    public async Task<UserRefreshToken> RequireRecoveryAuthorizationAsync(int userId, CancellationToken cancellationToken = default)
        => await FindRecoveryAuthorizationAsync(userId, cancellationToken)
            ?? throw new BusinessRuleException(ErrorCode.MfaRecoveryAuthorizationInvalid);

    /// <summary>Butun vaxt yoxlamalarini enjekte edilmis saatdan UTC ile hesablayir.</summary>
    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}
