namespace ECafe.Domain.Entities;

public sealed class FeedbackOperation
{
    public int UserId { get; set; }
    public Guid RequestId { get; set; }
    public string Scope { get; set; } = "";
    public int? ScopeRestaurantId { get; set; }
    public string Kind { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    public int ThreadId { get; set; }
    public int EntryId { get; set; }
    public int Version { get; set; }
    public DateTime AppliedAtUtc { get; set; }
}
