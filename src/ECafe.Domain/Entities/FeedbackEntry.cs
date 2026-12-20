namespace ECafe.Domain.Entities;

public sealed class FeedbackEntry
{
    public int Id { get; set; }
    public int ThreadId { get; set; }
    public FeedbackThread Thread { get; set; } = null!;
    public int Sequence { get; set; }
    public string Kind { get; set; } = "";
    public int ActorUserId { get; set; }
    public string AuthorKind { get; set; } = "";
    public string Body { get; set; } = "";
    public int? ImageFileId { get; set; }
    public File? ImageFile { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
