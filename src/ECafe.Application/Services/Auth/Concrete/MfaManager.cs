using System.Security.Claims;
using System.Security.Cryptography;
using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Auth;
using ECafe.Application.Repositories.User;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using UserEntity = ECafe.Domain.Entities.User;

namespace ECafe.Application.Services.Auth.Concrete;

public sealed class MfaManager(
    IBaseRepository<UserMfa> credentials, IUserRepository users, IUserRefreshTokenRepository tokens,
    IApplicationDbTransactionFactory transactions, ILoginAttemptService attempts,
    IUserSessionStateCache sessions, IHttpContextAccessor http, IOptions<MfaOptions> options,
    TimeProvider clock, IMfaCredentialService codes, IMfaSecurityNotifier securityNotifier) : IMfaService
{
    private const int AttemptLimit = 5;
    private const int ChallengeMinutes = 5;

    /// <summary>Parol yoxlamasindan sonra istifadeci kilidi daxilinde hash-li, qisaomurlu sorqu yaradir; sessiya yaratmir.</summary>
    public async Task<MfaChallengeDto?> BeginLoginAsync(UserEntity user)
    {
        if (user.RoleId != (int)RoleCode.SuperAdmin) return null;
        var credential = await CredentialAsync(user.Id);
        if (credential?.EnabledAt == null)
        {
            if (options.Value.RequireForSuperAdmins) throw new ForbiddenException(ErrorCode.MfaEnrollmentRequired);
            return null;
        }
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        credential.ChallengeHash = MfaSecrets.Hash(token);
        credential.ChallengeExpiresAt = Now().AddMinutes(ChallengeMinutes);
        credential.ChallengeSessionVersion = user.SessionVersion;
        credential.FailedAttempts = 0;
        await credentials.SaveChangesAsync();
        return new(token, credential.ChallengeExpiresAt.Value);
    }

    /// <summary>Tesdiqden evvel yalniz hash uzre hesab ID-sini tapir; kilidden sonra cari qeyd yeniden oxunur.</summary>
    public Task<int?> FindChallengeUserAsync(string challengeToken)
        => challengeToken is not { Length: 64 } || !challengeToken.All(char.IsAsciiHexDigit)
            ? Task.FromResult<int?>(null)
            : credentials.Query(x => x.ChallengeHash == MfaSecrets.Hash(challengeToken))
                .Select(x => (int?)x.UserId).SingleOrDefaultAsync();

    /// <summary>Cagiranin transaction ve user kilidi altinda challenge, OTP ve ya birdefelik berpa kodunu atomik isledir.</summary>
    public async Task<bool> VerifyLoginAsync(UserEntity user, MfaVerifyRequestDto request)
    {
        var credential = await CredentialAsync(user.Id);
        if (credential == null || !HasValidLoginChallenge(credential, user, request.ChallengeToken)) return false;
        if (!codes.TryUseLoginCode(credential, request.Code, Now()))
        {
            credential.FailedAttempts++;
            if (credential.FailedAttempts >= AttemptLimit) credential.ChallengeHash = null;
            return false;
        }
        credential.ChallengeHash = null;
        credential.ChallengeExpiresAt = null;
        credential.FailedAttempts = 0;
        return true;
    }

    /// <summary>Adi rollari deyismir; admin ucun qeydiyyat ve ya mecburi rejim aktivdirse MFA teleb edir.</summary>
    public async Task<bool> RequiresMfaAsync(UserEntity user)
        => user.RoleId == (int)RoleCode.SuperAdmin && (options.Value.RequireForSuperAdmins
            || await credentials.Query(x => x.UserId == user.Id && x.EnabledAt != null).AnyAsync());

    /// <summary>MFA tesdiqini Redis ve JWT-deki frontend melumatindan deyil, cari cihaz sessiyasinin DB qeydinden oxuyur.</summary>
    public Task<bool> IsSessionVerifiedAsync(int userId, string sessionId, CancellationToken cancellationToken = default)
        => tokens.Query(x => x.UserId == userId && x.SessionId == sessionId && x.MfaVerified
            && x.RevokedAt == null && x.ExpiresAt > Now()).AnyAsync(cancellationToken);

    public async Task<MfaStatusDto> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var user = await CurrentAdminAsync(cancellationToken);
        var credential = await credentials.Query(x => x.UserId == user.Id).SingleOrDefaultAsync(cancellationToken);
        return new(credential?.EnabledAt != null, options.Value.RequireForSuperAdmins || credential?.EnabledAt != null,
            credential == null ? 0 : codes.CountRecoveryCodes(credential));
    }

    public async Task<MfaEnrollmentDto> BeginEnrollmentAsync(MfaEnrollmentRequestDto request, CancellationToken cancellationToken = default)
    {
        ValidatePasswordInput(request.CurrentPassword);
        await using var transaction = await transactions.BeginTransactionAsync(cancellationToken);
        await tokens.AcquireUserLockAsync(CurrentUserId());
        var user = await CurrentAdminAsync(cancellationToken);
        await CheckPasswordAsync(user, request.CurrentPassword, transaction, cancellationToken);
        var credential = await CredentialAsync(user.Id);
        if (credential?.EnabledAt != null) throw new BusinessRuleException(ErrorCode.MfaAlreadyEnabled);
        if (credential == null)
        {
            credential = new UserMfa { UserId = user.Id };
            await credentials.Add(credential);
        }
        var enrollment = codes.CreateEnrollment(credential, user.Email, CurrentSessionId(), user.SessionVersion, Now());
        await credentials.SaveChangesAsync();
        await transaction.CommitAsync(cancellationToken);
        return enrollment;
    }

    public async Task<MfaRecoveryCodesDto> ConfirmEnrollmentAsync(MfaCodeRequestDto request, CancellationToken cancellationToken = default)
    {
        ValidateCodeInput(request.Code);
        await using var transaction = await transactions.BeginTransactionAsync(cancellationToken);
        await tokens.AcquireUserLockAsync(CurrentUserId());
        var user = await CurrentAdminAsync(cancellationToken);
        await attempts.EnsureNotLockedOutAsync(user.Email);
        var credential = RequirePendingEnrollment(await CredentialAsync(user.Id), user);
        if (!codes.TryConfirmEnrollment(credential, request.Code, Now()))
        {
            credential.FailedAttempts++;
            await RecordFailedCodeAsync(user, transaction, cancellationToken);
        }
        var recoveryCodes = codes.ReplaceRecoveryCodes(credential);
        await SecurityChangeAsync(user, credential, AuditActions.MfaEnabled, transaction, cancellationToken);
        return new(recoveryCodes);
    }

    public async Task<MfaRecoveryCodesDto> RegenerateRecoveryCodesAsync(MfaRecoveryCodesRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ValidatePasswordInput(request.CurrentPassword);
        ValidateCodeInput(request.Code);
        await using var transaction = await transactions.BeginTransactionAsync(cancellationToken);
        await tokens.AcquireUserLockAsync(CurrentUserId());
        var user = await CurrentAdminAsync(cancellationToken);
        await CheckPasswordAsync(user, request.CurrentPassword, transaction, cancellationToken);
        var credential = await CredentialAsync(user.Id);
        if (credential?.EnabledAt == null || !codes.TryUseAuthenticatorCode(credential, request.Code, Now()))
            await RecordFailedCodeAsync(user, transaction, cancellationToken);
        var recoveryCodes = codes.ReplaceRecoveryCodes(credential!);
        await SecurityChangeAsync(user, credential!, AuditActions.MfaRecoveryCodesRegenerated, transaction, cancellationToken);
        return new(recoveryCodes);
    }

    /// <summary>API-den gelen kodun olcusunu mehdudlasdirir ki, OTP ve berpa yoxlamasi sabit kicik yukle islesin.</summary>
    private static void ValidateCodeInput(string code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 64) throw new BusinessRuleException(ErrorCode.MfaInvalidCode);
    }

    /// <summary>BCrypt ucun hedsiz input qebul etmir; yalniz cari parol yeniden tesdiq edilir.</summary>
    private static void ValidatePasswordInput(string password)
    {
        if (string.IsNullOrEmpty(password) || password.Length > 256) throw new BusinessRuleException(ErrorCode.InvalidCredentials);
    }

    /// <summary>Cari user kilidi altinda tracking-li MFA qeydini oxuyur.</summary>
    private Task<UserMfa?> CredentialAsync(int userId)
        => credentials.QueryTracked(x => x.UserId == userId).SingleOrDefaultAsync();

    /// <summary>Kilid altinda yeniden oxunmus challenge-in cari hesab, versiya, muddet ve cehd limitine uygunlugunu yoxlayir.</summary>
    private bool HasValidLoginChallenge(UserMfa credential, UserEntity user, string challengeToken)
        => user.RoleId == (int)RoleCode.SuperAdmin && user.IsActive && credential.EnabledAt != null
            && credential.ChallengeHash != null && credential.ChallengeExpiresAt is { } expiresAt && expiresAt > Now()
            && credential.ChallengeSessionVersion == user.SessionVersion && credential.FailedAttempts < AttemptLimit
            && MfaSecrets.MatchesHash(credential.ChallengeHash, challengeToken);

    /// <summary>Enrollment-i yalniz baglandigi cari cihaz ve versiya ucun qaytarir; kohne xeta kodlarinin sirasini saxlayir.</summary>
    private UserMfa RequirePendingEnrollment(UserMfa? credential, UserEntity user)
    {
        if (credential?.EnabledAt != null) throw new BusinessRuleException(ErrorCode.MfaAlreadyEnabled);
        if (credential?.PendingProtectedSecret == null || credential.PendingExpiresAt is not { } expiresAt || expiresAt <= Now()
            || credential.PendingSessionId != CurrentSessionId() || credential.PendingSessionVersion != user.SessionVersion
            || credential.FailedAttempts >= AttemptLimit) throw new BusinessRuleException(ErrorCode.MfaChallengeInvalid);
        return credential;
    }

    /// <summary>Testlerde deyisen saatla eyni UTC anini istifade edir.</summary>
    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    /// <summary>Hesabi yalniz serverin tesdiqlediyi principal-dan secir.</summary>
    private int CurrentUserId() => int.TryParse(http.HttpContext?.User.FindFirstValue(AuthenticationClaimTypes.UserId), out var id)
        && id > 0 ? id : throw new UnauthorizedException(ErrorCode.SessionInvalid);

    /// <summary>Enrollment-i cari cihazla baglamaq ucun movcud sessiya claim-ini teleb edir.</summary>
    private string CurrentSessionId() => http.HttpContext?.User.FindFirstValue(AuthenticationClaimTypes.SessionId)
        is { Length: > 0 and <= 64 } value ? value : throw new UnauthorizedException(ErrorCode.SessionInvalid);

    /// <summary>Gecikmis JWT ve paralel logout MFA ayarlarini deyise bilmesin deye cari DB sessiyasini yeniden yoxlayir.</summary>
    private async Task<UserEntity> CurrentAdminAsync(CancellationToken cancellationToken)
    {
        var user = await users.GetByIdWithAuthDetailsTrackedAsync(CurrentUserId());
        var version = http.HttpContext?.User.FindFirstValue(AuthenticationClaimTypes.SessionVersion);
        if (user == null || !user.IsActive || user.IsDeleted || !int.TryParse(version, out var parsed) || parsed != user.SessionVersion
            || !await tokens.Query(x => x.UserId == user.Id && x.SessionId == CurrentSessionId()
                && x.RevokedAt == null && x.ExpiresAt > Now()).AnyAsync(cancellationToken))
            throw new UnauthorizedException(ErrorCode.SessionInvalid);
        if (user.RoleId != (int)RoleCode.SuperAdmin) throw new ForbiddenException(ErrorCode.AccessDenied);
        return user;
    }

    /// <summary>Cari parolu yeniden yoxlayir; ugursuzluq saygacini rollback etmeden commit edir.</summary>
    private async Task CheckPasswordAsync(UserEntity user, string password, IApplicationDbTransaction transaction, CancellationToken cancellationToken)
    {
        await attempts.EnsureNotLockedOutAsync(user.Email);
        if (!string.IsNullOrEmpty(user.Password) && BCrypt.Net.BCrypt.Verify(password, user.Password)) return;
        await attempts.RecordFailureAsync(user, user.Email, "MfaReauthentication");
        await transaction.CommitAsync(cancellationToken);
        throw new BusinessRuleException(ErrorCode.InvalidCredentials);
    }

    /// <summary>Yanlis OTP saygacini ve hesab kilidini eyni transaction-da saxlayir; kodu loglamir.</summary>
    private async Task RecordFailedCodeAsync(UserEntity user, IApplicationDbTransaction transaction, CancellationToken cancellationToken)
    {
        await attempts.RecordFailureAsync(user, user.Email, nameof(ErrorCode.MfaInvalidCode));
        await credentials.SaveChangesAsync();
        await transaction.CommitAsync(cancellationToken);
        throw new BusinessRuleException(ErrorCode.MfaInvalidCode);
    }

    /// <summary>MFA deyisikliyini audit/outbox ile commit edir, butun kohne sessiyalari baglayir ve yalniz sonra keshi legv edir.</summary>
    private async Task SecurityChangeAsync(UserEntity user, UserMfa credential, string action,
        IApplicationDbTransaction transaction, CancellationToken cancellationToken)
    {
        var now = Now();
        user.SessionVersion++;
        credential.ChallengeHash = null;
        credential.ChallengeExpiresAt = null;
        foreach (var token in await tokens.GetActiveByUserIdTrackedAsync(user.Id, now)) token.RevokedAt = now;
        await securityNotifier.RecordChangeAsync(user, action, now);
        await credentials.SaveChangesAsync();
        await transaction.CommitAsync(cancellationToken);
        await sessions.InvalidateAsync(user.Id);
    }
}
