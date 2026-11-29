namespace ECafe.Application.Services.Auth.Abstract;

public sealed record UserSessionState(bool IsActive, int SessionVersion, bool HasRequiredStaffProfile = true);

/// <summary>Adı çağırış uyğunluğu üçün saxlanır; qərarlar cari bazadan verilir, invalidation açıq bağlantıları yoxlayıb köhnə açarları təmizləyir.</summary>
public interface IUserSessionStateCache
{
    Task<UserSessionState?> GetAsync(int userId);

    Task<bool> IsSessionActiveAsync(int userId, string sessionId);

    Task InvalidateAsync(int userId);

    Task InvalidateSessionAsync(int userId, string sessionId);
}
