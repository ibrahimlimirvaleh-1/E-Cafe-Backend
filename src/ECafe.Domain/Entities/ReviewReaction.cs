namespace ECafe.Domain.Entities;

public sealed class ReviewReaction
{
    public int ReviewId { get; set; }
    public int UserId { get; set; }
    public bool IsLiked { get; set; }
    public int Version { get; set; }
    public Review Review { get; set; } = null!;
}
