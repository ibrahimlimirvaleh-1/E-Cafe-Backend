namespace ECafe.Domain.Entities;

public sealed class ReviewReply
{
    public int ReviewId { get; set; }
    public string? Body { get; set; }
    public int Version { get; set; }
    public int ChangedByUserId { get; set; }
    public DateTime ChangedAt { get; set; }
    public bool IsEdited { get; set; }
    public Review Review { get; set; } = null!;
}
