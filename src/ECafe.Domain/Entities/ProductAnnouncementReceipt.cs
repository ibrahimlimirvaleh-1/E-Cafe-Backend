namespace ECafe.Domain.Entities;

public sealed class ProductAnnouncementReceipt
{
    public int AnnouncementId { get; set; }
    public int Version { get; set; }
    public int UserId { get; set; }
    public int RoleId { get; set; }
    public DateTime AcknowledgedAtUtc { get; set; }
}
