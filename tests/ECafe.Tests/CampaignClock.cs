namespace ECafe.Tests;

/// <summary>Yalnız kampaniya testinin lokal saatını idarə edir.</summary>
internal sealed class CampaignClock(DateTimeOffset utcNow) : TimeProvider
{
    internal DateTimeOffset UtcNow { get; set; } = utcNow;
    /// <summary>Test ssenarisinin seçdiyi UTC anını qaytarır.</summary>
    public override DateTimeOffset GetUtcNow() => UtcNow;
}
