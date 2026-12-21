namespace ECafe.Domain.Entities;

public sealed class AudienceEmailDelivery
{
    public int NotificationId { get; set; }
    public Notification Notification { get; set; } = null!;
    public string Kind { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime? NextAttemptAt { get; set; }
    public DateTime? LockedUntil { get; set; }
    public Guid? LeaseId { get; set; }
    public int Attempts { get; set; }
    public string? ErrorCode { get; set; }
}
