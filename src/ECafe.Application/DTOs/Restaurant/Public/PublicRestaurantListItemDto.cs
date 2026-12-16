using ECafe.Domain.Constants;
using ECafe.Application.DTOs.Restaurant;

namespace ECafe.Application.DTOs.Restaurant.Public;

public class PublicRestaurantListItemDto
{
    public ECafe.Application.DTOs.RestaurantCampaigns.PublicCampaignSummary Campaigns { get; set; } = ECafe.Application.DTOs.RestaurantCampaigns.PublicCampaignSummary.Empty;
    public int Id { get; set; }
    public string Name { get; set; } = null!;
    public string Location { get; set; } = null!;
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? PlaceId { get; set; }
    public string Phone { get; set; } = null!;
    public int? RestaurantGroupId { get; set; }
    public string? RestaurantGroupName { get; set; }
    public string? BranchName { get; set; }
    public decimal? RatingAverage { get; set; }
    public int? RatingCount { get; set; }
    public int CancellationWindowMinutes { get; set; }
    public int ReservationPreBlockMinutes { get; set; }
    public int TableTurnoverBufferMinutes { get; set; }
    public int PaymentHoldMinutes { get; set; }
    public int RestaurantResponseMinutes { get; set; }
    public decimal? DepositAmount { get; set; }
    public DateOnly DepositDate { get; set; }
    public string TimeZone { get; set; } = RestaurantDefaults.TimeZone;
    public List<RestaurantWorkingHourDto> WorkingHours { get; set; } = [];
    public bool IsOpen { get; set; }
    public string OpenStatus { get; set; } = "Closed";
    public RestaurantWorkingHourDto? TodayWorkingHours { get; set; }
    public List<string> ImageUrls { get; set; } = [];
}
