namespace ECafe.Domain.Entities;

public sealed class VisitFeedbackReaction
{
    public int ReviewId { get; set; }
    public int UserId { get; set; }
    public bool IsLiked { get; set; }
    public int Version { get; set; }
    public VisitFeedback Review { get; set; } = null!;
}
