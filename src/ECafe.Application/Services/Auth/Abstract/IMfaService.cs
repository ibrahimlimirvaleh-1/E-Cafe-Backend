using ECafe.Application.DTOs.Auth;
using ECafe.Domain.Entities;

namespace ECafe.Application.Services.Auth.Abstract;

public interface IMfaService
{
    Task<MfaChallengeDto?> BeginLoginAsync(Domain.Entities.User user);
    Task<int?> FindChallengeUserAsync(string challengeToken);
    Task<MfaLoginVerification> VerifyLoginAsync(Domain.Entities.User user, MfaVerifyRequestDto request);
    Task<bool> RequiresMfaAsync(Domain.Entities.User user);
    Task<bool> IsSessionVerifiedAsync(int userId, string sessionId, CancellationToken cancellationToken = default);
    Task<MfaStatusDto> GetStatusAsync(CancellationToken cancellationToken = default);
    Task<MfaEnrollmentDto> BeginEnrollmentAsync(MfaEnrollmentRequestDto request, CancellationToken cancellationToken = default);
    Task<MfaRecoveryCodesDto> ConfirmEnrollmentAsync(MfaCodeRequestDto request, CancellationToken cancellationToken = default);
    Task<MfaRecoveryCodesDto> RegenerateRecoveryCodesAsync(MfaRecoveryCodesRequestDto request, CancellationToken cancellationToken = default);
    Task<MfaEnrollmentDto> BeginReplacementAsync(MfaEnrollmentRequestDto request, CancellationToken cancellationToken = default);
    Task<MfaRecoveryCodesDto> ConfirmReplacementAsync(MfaCodeRequestDto request, CancellationToken cancellationToken = default);
}
