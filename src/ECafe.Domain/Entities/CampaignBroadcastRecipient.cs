namespace ECafe.Domain.Entities;

public sealed class CampaignBroadcastRecipient
{
    public int PublicationId { get; set; }
    public CampaignPublication Publication { get; set; } = null!;
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public int NotificationId { get; set; }
    public Notification Notification { get; set; } = null!;
    public string Language { get; set; } = "az";
    public int EmailAttempts { get; set; }
    public DateTime? EmailCompletedAt { get; set; }
    public DateTime? EmailSentAt { get; set; }
    public DateTime? EmailNextAttemptAt { get; set; }
    public DateTime? EmailLockedUntil { get; set; }
    public Guid? EmailLeaseId { get; set; }
    public string? EmailErrorCode { get; set; }
}
