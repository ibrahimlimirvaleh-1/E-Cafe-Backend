using ECafe.Application.DTOs.Auth;
using ECafe.Domain.Entities;

namespace ECafe.Application.Services.Auth.Abstract;

public interface IMfaCredentialService
{
    MfaEnrollmentDto CreateEnrollment(UserMfa credential, string email, string sessionId, int sessionVersion, DateTime now);
    bool TryActivatePendingSecret(UserMfa credential, string code, DateTime now);
    MfaVerificationKind VerifyLoginCode(UserMfa credential, string code, DateTime now);
    MfaEnrollmentDto CreateReplacement(UserMfa credential, string email, string sessionId, int sessionVersion, DateTime expiresAt);
    MfaEnrollmentDto ResumePendingSetup(UserMfa credential, string email);
    bool TryUseAuthenticatorCode(UserMfa credential, string code, DateTime now);
    string[] ReplaceRecoveryCodes(UserMfa credential);
    int CountRecoveryCodes(UserMfa credential);
}
