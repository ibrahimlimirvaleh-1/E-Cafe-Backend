namespace ECafe.Application.DTOs.Auth;

public sealed record MfaStatusDto(bool Enabled, bool Required, int RecoveryCodesRemaining,
    bool CanReplaceAuthenticator = false, DateTime? RecoveryAuthorizationExpiresAt = null);
public sealed record MfaChallengeDto(string ChallengeToken, DateTime ExpiresAt);
public sealed record MfaEnrollmentDto(string SharedKey, string AuthenticatorUri, DateTime ExpiresAt);
public sealed record MfaRecoveryCodesDto(IReadOnlyList<string> RecoveryCodes);
public sealed class MfaVerifyRequestDto
{
    public string ChallengeToken { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
}
public sealed class MfaEnrollmentRequestDto
{
    public string CurrentPassword { get; set; } = string.Empty;
}
public sealed class MfaCodeRequestDto
{
    public string Code { get; set; } = string.Empty;
}
public sealed class MfaRecoveryCodesRequestDto
{
    public string CurrentPassword { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
}
