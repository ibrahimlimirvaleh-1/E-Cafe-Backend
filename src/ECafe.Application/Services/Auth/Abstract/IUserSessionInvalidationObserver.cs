namespace ECafe.Application.Services.Auth.Abstract;

/// <summary>Commit olunmuş sessiya dəyişikliyindən sonra açıq bağlantıların canlı vəziyyətini yenidən yoxlayır.</summary>
public interface IUserSessionInvalidationObserver
{
    Task RevalidateAsync(int userId, string? sessionId = null);
}
