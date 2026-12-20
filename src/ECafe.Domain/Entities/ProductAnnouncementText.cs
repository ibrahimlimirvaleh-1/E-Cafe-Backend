namespace ECafe.Domain.Entities;

public sealed class ProductAnnouncementText
{
    public int AnnouncementId { get; set; }
    public string Language { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string? ButtonLabel { get; set; }
}
