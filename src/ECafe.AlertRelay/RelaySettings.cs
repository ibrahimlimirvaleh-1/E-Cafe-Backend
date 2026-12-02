using System.Text.RegularExpressions;

namespace ECafe.AlertRelay;

public sealed class RelaySettings
{
    public string SigningSecret { get; init; } = "";
    public string TelegramToken { get; init; } = "";
    public long ChatId { get; init; }
    public string ProjectId { get; init; } = "";
    public string Organization { get; init; } = "";
    public string Environment { get; init; } = "Production";
    public string DataDirectory { get; init; } = "/data";
    public string ListenUrl { get; init; } = "http://127.0.0.1:8095";
    public bool EnableDelivery { get; init; } = true;
    public const int BodyLimit = 131072;

    /// <summary>Yalniz bir layihe ve sexsi chat secilir; yanlis konfiqurasiya sirrleri gostermeden dayanir.</summary>
    public void Validate()
    {
        if (SigningSecret.Length is < 32 or > 512 || SigningSecret.Any(char.IsWhiteSpace)
            || !Regex.IsMatch(TelegramToken, @"\A[0-9]{6,16}:[A-Za-z0-9_-]{25,100}\z")
            || ChatId <= 0 || !Regex.IsMatch(ProjectId, @"\A[1-9][0-9]{0,19}\z")
            || !Regex.IsMatch(Organization, @"\A[a-z0-9][a-z0-9-]{0,63}\z")
            || Environment != "Production" || !Path.IsPathFullyQualified(DataDirectory)
            || ListenUrl is not ("http://127.0.0.1:8095" or "http://0.0.0.0:8080"))
            throw new InvalidOperationException("Alert relay configuration is invalid; values withheld.");
    }
}

public sealed record AlertEvent(string ProjectId, string IssueId, string EventId, string Level);
public sealed record Delivery(string Key, string Lease, string ProjectId, string IssueId, string Level, int Count);
public enum EnqueueResult { Accepted, Duplicate, Full }
public enum SendDisposition { Accepted, Retry, PermanentFailure }
public sealed record SendOutcome(SendDisposition Disposition, int RetryAfterSeconds = 0);
