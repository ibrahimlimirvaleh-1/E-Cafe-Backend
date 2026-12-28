namespace ECafe.Domain.Entities;

public sealed class VisitFeedbackOperation
{
    public int UserId { get; set; }
    public Guid RequestId { get; set; }
    public int RestaurantId { get; set; }
    public int ReviewId { get; set; }
    public int TargetId { get; set; }
    public int VisitId { get; set; }
    public int? ItemId { get; set; }
    public string Audience { get; set; } = null!;
    public string Kind { get; set; } = null!;
    public string Fingerprint { get; set; } = null!;
    public DateTime AppliedAt { get; set; }
}
