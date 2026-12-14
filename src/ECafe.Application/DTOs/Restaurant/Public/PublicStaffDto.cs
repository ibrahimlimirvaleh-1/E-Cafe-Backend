namespace ECafe.Application.DTOs.Restaurant.Public;

public class PublicStaffDto
{
    public int Id { get; set; }
    public string Name { get; set; } = null!;
    public string Surname { get; set; } = null!;
    public decimal? Rating { get; set; }
    public string Role { get; set; } = null!;
    public decimal? ServiceFeePercent { get; set; }
    public string? FileUrl { get; set; }
}
