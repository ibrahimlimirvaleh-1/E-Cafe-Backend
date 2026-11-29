using ECafe.Application.Repositories.User;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Services.Auth.Abstract;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace ECafe.Infrastructure.Redis;

/// <summary>Mövcud interfeysi saxlayır, lakin sessiya qərarını TTL-li Redis məlumatından deyil, cari bazadan verir.</summary>
public sealed class UserSessionStateCache : IUserSessionStateCache
{
    private readonly IUserRepository _userRepository;
    private readonly IUserRefreshTokenRepository _refreshTokenRepository;
    private readonly AuthorizationCacheInvalidator _invalidator;
    private readonly IUserSessionInvalidationObserver? _connections;

    /// <summary>Əvvəlki DI çağırışlarını qoruyur; API-də müşahidəçi açıq hub-ları yoxlayır, hubsuz hostlarda əlavə asılılıq tələb olunmur.</summary>
    public UserSessionStateCache(IDistributedCache cache, IUserRepository userRepository,
        IUserRefreshTokenRepository refreshTokenRepository, IConfiguration configuration,
        ILogger<UserSessionStateCache> logger, IUserSessionInvalidationObserver? connections = null)
    {
        _userRepository = userRepository;
        _refreshTokenRepository = refreshTokenRepository;
        _invalidator = new(cache, logger);
        _connections = connections;
    }

    /// <summary>Aktivliyi, versiyanı və işçi profilinin mövcudluğunu bazadan oxuyur; köhnə Redis və ya müştəri JWT-si ilə giriş vermir.</summary>
    public async Task<UserSessionState?> GetAsync(int userId)
    {
        var state = await _userRepository.GetSessionStateAsync(userId);
        return state is null ? null : new(state.Value.IsActive, state.Value.SessionVersion, state.Value.HasRequiredStaffProfile);
    }

    /// <summary>Cihaz sessiyasının ləğvini və bitmə vaxtını hər dəfə bazadan yoxlayır; gecikmiş keş yazısı sessiyanı diriltmir.</summary>
    public Task<bool> IsSessionActiveAsync(int userId, string sessionId)
        => _refreshTokenRepository.HasActiveUserSessionAsync(userId, sessionId, DateTime.UtcNow);

    /// <summary>Commitdən sonra açıq bağlantıları yoxlayır, ardınca köhnə Redis açarını təmizləyir; aktiv yeni sessiyanı kor-koranə bağlamır.</summary>
    public async Task InvalidateAsync(int userId)
    {
        if (_connections != null) await _connections.RevalidateAsync(userId);
        await _invalidator.InvalidateAsync($"user-session-state:{userId}");
    }

    /// <summary>Yalnız ləğv olunan cihazın bağlantılarını yoxlayır; Redis dayananda da digər cihazların sessiyasına toxunmur.</summary>
    public async Task InvalidateSessionAsync(int userId, string sessionId)
    {
        if (_connections != null) await _connections.RevalidateAsync(userId, sessionId);
        await _invalidator.InvalidateAsync($"user-session-active:{userId}:{sessionId}");
    }
}
