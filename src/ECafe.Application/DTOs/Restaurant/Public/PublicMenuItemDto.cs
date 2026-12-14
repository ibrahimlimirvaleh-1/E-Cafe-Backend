namespace ECafe.Application.DTOs.Restaurant.Public;

public class PublicMenuItemDto
{
    public int Id { get; set; }
    public string Name { get; set; } = null!;
    public string? Description { get; set; }
    public decimal BasePrice { get; set; }
    public int SalesCount { get; set; }
    public string? FileUrl { get; set; }
}
