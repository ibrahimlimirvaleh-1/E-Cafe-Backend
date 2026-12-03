namespace ECafe.Application.Services.Auth.Abstract;

public interface IMfaSecurityNotifier
{
    /// <summary>Yalniz cagiranin transaction-ina audit ve outbox yazisi elave edir; commit ve sessiya legvi etmir.</summary>
    Task RecordChangeAsync(Domain.Entities.User user, string action, DateTime now);
}
