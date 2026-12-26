using ECafe.Domain.Constants;
using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities;

public partial class Restaurant : AuditableSoftDeletableEntity<int>
{
    public string Name { get; set; } = null!;

    public string Location { get; set; } = null!;

    public double? Latitude { get; set; }

    public double? Longitude { get; set; }

    public string? PlaceId { get; set; }

    public string Phone { get; set; } = null!;

    public int? RestaurantGroupId { get; set; }

    public string? BranchName { get; set; }

    public decimal? RatingAverage { get; set; }

    public int? RatingCount { get; set; }

    public int CancellationWindowMinutes { get; set; }

    public int ReservationPreBlockMinutes { get; set; }

    public int TableTurnoverBufferMinutes { get; set; }

    public int NoShowGraceMinutes { get; set; }

    public int PaymentHoldMinutes { get; set; }

    public int RestaurantResponseMinutes { get; set; }

    public decimal ServiceFeePercent { get; set; }

    public int StaffSettlementPeriod { get; set; }

    public string TimeZone { get; set; } = RestaurantDefaults.TimeZone;
    public int ReportDayStartHour { get; set; }
    public long ReportDayVersion { get; set; } = 1;


    public bool IsActive { get; set; }

    public bool MobilePushEnabled { get; set; }

    public bool ShowMobileDownloadLink { get; set; }

    public bool ReservationPreselectionEnabled { get; set; }

    public bool TablePanoramaEnabled { get; set; }
    public int TablePanoramaVersion { get; set; } = 1;

    public long ReservationPreselectionVersion { get; set; } = 1;

    public virtual List<File>? Files { get; set; }

    public virtual RestaurantGroup? RestaurantGroup { get; set; }

    public virtual ICollection<Category> Categories { get; set; } = new List<Category>();

    public virtual ICollection<Order> Orders { get; set; } = new List<Order>();

    public virtual ICollection<Payment> Payments { get; set; } = new List<Payment>();

    public virtual ICollection<Reservation> Reservations { get; set; } = new List<Reservation>();

    public virtual ICollection<TableSession> TableSessions { get; set; } = new List<TableSession>();

    public virtual ICollection<Table> Tables { get; set; } = new List<Table>();

    public virtual ICollection<UserRestaurant> UserRestaurants { get; set; } = new List<UserRestaurant>();

    public virtual ICollection<RestaurantContract> Contracts { get; set; } = new List<RestaurantContract>();

    public virtual ICollection<RestaurantWorkingHour> WorkingHours { get; set; } = new List<RestaurantWorkingHour>();

    public virtual ICollection<RestaurantDepositRule> DepositRules { get; set; } = new List<RestaurantDepositRule>();
}
