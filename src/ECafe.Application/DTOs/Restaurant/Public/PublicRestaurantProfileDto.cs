namespace ECafe.Application.DTOs.Restaurant.Public;

public class PublicRestaurantProfileDto
{
    public PublicRestaurantDetailDto Restaurant { get; set; } = null!;
    public List<PublicTableDto> Tables { get; set; } = [];
    public List<PublicMenuCategoryDto> Menu { get; set; } = [];
    public List<PublicStaffDto> Staff { get; set; } = [];
}
