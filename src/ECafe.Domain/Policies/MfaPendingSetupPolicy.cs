using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;

namespace ECafe.Domain.Policies;

/// <summary>Gozleyen MFA sirrinin meqsed, cihaz, versiya, muddet ve cehd qaydalarini DB-den asililiq olmadan yoxlayir.</summary>
public static class MfaPendingSetupPolicy
{
    private const int AttemptLimit = 5;

    /// <summary>Ilkin qeydiyyati aktiv MFA ve telefon evezlemesinden ayirir; movcud xeta ardicilligini saxlayir.</summary>
    public static UserMfa RequireEnrollment(UserMfa? credential, string sessionId, int sessionVersion, DateTime now)
    {
        if (credential?.EnabledAt != null) throw new BusinessRuleException(ErrorCode.MfaAlreadyEnabled);
        if (credential == null || credential.PendingIsReplacement) throw new BusinessRuleException(ErrorCode.MfaChallengeInvalid);
        return RequireBinding(credential, sessionId, sessionVersion, now);
    }

    /// <summary>Evezlemeni yalniz aktiv MFA, eyni ilkin berpa muddeti ve cari cihazin gozleyen sirri ucun qebul edir.</summary>
    public static UserMfa RequireReplacement(UserMfa? credential, DateTime? authorizedUntil,
        string sessionId, int sessionVersion, DateTime now)
    {
        if (credential?.EnabledAt == null || !credential.PendingIsReplacement || credential.PendingExpiresAt != authorizedUntil)
            throw new BusinessRuleException(ErrorCode.MfaChallengeInvalid);
        return RequireBinding(credential, sessionId, sessionVersion, now);
    }

    /// <summary>Her iki meqsed ucun eyni cihaz, versiya, bitme ani ve ayri cehd limitini yan tesirsiz yoxlayir.</summary>
    private static UserMfa RequireBinding(UserMfa credential, string sessionId, int sessionVersion, DateTime now)
    {
        if (credential.PendingProtectedSecret == null || credential.PendingExpiresAt is not { } expiresAt || expiresAt <= now
            || credential.PendingSessionId != sessionId || credential.PendingSessionVersion != sessionVersion
            || credential.PendingFailedAttempts >= AttemptLimit) throw new BusinessRuleException(ErrorCode.MfaChallengeInvalid);
        return credential;
    }
}
