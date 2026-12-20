namespace ECafe.Domain.Entities;

public sealed class FeedbackThread
{
    public int Id { get; set; }
    public int CustomerUserId { get; set; }
    public string Destination { get; set; } = "";
    public int? RestaurantId { get; set; }
    public Restaurant? Restaurant { get; set; }
    public int? ReservationId { get; set; }
    public int? OrderId { get; set; }
    public string Status { get; set; } = "new";
    public int Version { get; set; } = 1;
    public int LastSequence { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public ICollection<FeedbackEntry> Entries { get; set; } = [];
    public ICollection<FeedbackRead> Reads { get; set; } = [];
}
