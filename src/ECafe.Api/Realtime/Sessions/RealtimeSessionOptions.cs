namespace ECafe.Api.Realtime.Sessions;

public sealed class RealtimeSessionOptions
{
    public const string SectionName = "SignalR:SessionValidation";
    public int IntervalSeconds { get; set; } = 5;
    public int QueryTimeoutSeconds { get; set; } = 3;
}
