namespace ECafe.Application.Services.Auth.Abstract;

/// <summary>Hub bağlantısının hesab, profil, versiya və cihaz sessiyasını cari bazaya əsasən birlikdə yoxlayır.</summary>
public interface IRealtimeSessionValidator
{
    Task<bool> IsActiveAsync(int userId, int sessionVersion, string sessionId, CancellationToken cancellationToken);
}
