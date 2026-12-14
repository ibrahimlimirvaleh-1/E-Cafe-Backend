namespace ECafe.Application.DTOs.Restaurant.Public;

public class PublicMenuCategoryDto
{
    public int Id { get; set; }
    public string Name { get; set; } = null!;
    public string Slug { get; set; } = null!;
    public int SortOrder { get; set; }
    public List<PublicMenuItemDto> Items { get; set; } = [];
}
