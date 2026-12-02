using ECafe.Shared.Diagnostics;

namespace ECafe.Api.Realtime.Sessions;

public sealed class RealtimeSessionValidationException : Exception
{
    /// <summary>DB/timeout ugursuzlugunu normal sessiya reddinden ayirir; orijinal sirrli metn ve Data kocurulmur.</summary>
    public RealtimeSessionValidationException(Exception cause)
        : base("Realtime session validation unavailable.", SafeDiagnosticException.ForLogging(cause)) { }
}
