namespace ECafe.Tests;

internal sealed class PreselectionConsentTestClock(DateTimeOffset instant) : TimeProvider
{
    /// <summary>PostgreSQL-in saxlamadığı 100ns qalığını deterministik verərək immediate/recovered receipt vaxtlarının eyniliyini yoxlayır.</summary>
    public override DateTimeOffset GetUtcNow() => instant;
}
