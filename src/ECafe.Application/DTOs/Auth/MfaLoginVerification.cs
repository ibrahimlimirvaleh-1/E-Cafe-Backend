namespace ECafe.Application.DTOs.Auth;

public readonly record struct MfaLoginVerification(MfaVerificationKind Kind, DateTime VerifiedAt)
{
    public bool IsValid => Kind is MfaVerificationKind.Authenticator or MfaVerificationKind.Recovery;
    public DateTime? RecoveryAuthorizationExpiresAt => Kind == MfaVerificationKind.Recovery
        ? VerifiedAt.AddMinutes(5) : null;
}
