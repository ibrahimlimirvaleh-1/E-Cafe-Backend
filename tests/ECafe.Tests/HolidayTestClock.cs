namespace ECafe.Tests;

internal sealed class HolidayTestClock(DateTimeOffset now) : TimeProvider
{
    internal DateTimeOffset Now { get; set; } = now;
    /// <summary>Yalnız testin idarə etdiyi UTC anını qaytarır; real sistem saatını dəyişmir.</summary>
    public override DateTimeOffset GetUtcNow() => Now;
}
