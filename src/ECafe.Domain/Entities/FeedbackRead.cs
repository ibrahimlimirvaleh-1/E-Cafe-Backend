namespace ECafe.Domain.Entities;

public sealed class FeedbackRead
{
    public int ThreadId { get; set; }
    public FeedbackThread Thread { get; set; } = null!;
    public int UserId { get; set; }
    public string Audience { get; set; } = "";
    public int LastReadSequence { get; set; }
    public DateTime ReadAtUtc { get; set; }
}
