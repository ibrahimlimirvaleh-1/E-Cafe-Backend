using ECafe.Application.DTOs.Auth;
using ECafe.Domain.Entities;

namespace ECafe.Application.Services.Auth.Abstract;

public interface IMfaCredentialService
{
    MfaEnrollmentDto CreateEnrollment(UserMfa credential, string email, string sessionId, int sessionVersion, DateTime now);
    bool TryConfirmEnrollment(UserMfa credential, string code, DateTime now);
    bool TryUseLoginCode(UserMfa credential, string code, DateTime now);
    bool TryUseAuthenticatorCode(UserMfa credential, string code, DateTime now);
    string[] ReplaceRecoveryCodes(UserMfa credential);
    int CountRecoveryCodes(UserMfa credential);
}
