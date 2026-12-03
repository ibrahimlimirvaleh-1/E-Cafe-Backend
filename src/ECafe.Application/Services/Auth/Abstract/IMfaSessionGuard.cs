using ECafe.Domain.Entities;
using UserEntity = ECafe.Domain.Entities.User;

namespace ECafe.Application.Services.Auth.Abstract;

public interface IMfaSessionGuard
{
    int UserId { get; }
    string SessionId { get; }
    Task<UserEntity> RequireCurrentAdminAsync(CancellationToken cancellationToken = default);
    Task<bool> IsVerifiedAsync(int userId, string sessionId, CancellationToken cancellationToken = default);
    Task<UserRefreshToken?> FindRecoveryAuthorizationAsync(int userId, CancellationToken cancellationToken = default);
    Task<UserRefreshToken> RequireRecoveryAuthorizationAsync(int userId, CancellationToken cancellationToken = default);
}
