using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities;

public sealed class VisitFeedback : AuditableSoftDeletableEntity<int>
{
    public int TargetId { get; set; }
    public int UserId { get; set; }
    public decimal Rating { get; set; }
    public string? Comment { get; set; }
    public DateTime? EditedAt { get; set; }
    public string? ReplyBody { get; set; }
    public DateTime? RepliedAt { get; set; }
    public VisitFeedbackTarget Target { get; set; } = null!;
    public User User { get; set; } = null!;
    public ICollection<VisitFeedbackReaction> Reactions { get; set; } = new List<VisitFeedbackReaction>();
    public ICollection<VisitFeedbackReport> Reports { get; set; } = new List<VisitFeedbackReport>();
}
