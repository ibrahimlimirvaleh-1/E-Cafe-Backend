namespace ECafe.Application.DTOs.Restaurant
{
    public class UpdateRestaurantRequest
    {
        public string Location { get; set; } = null!;

        public double? Latitude { get; set; }

        public double? Longitude { get; set; }

        public string? PlaceId { get; set; }

        public string Phone { get; set; } = null!;

        public int? RestaurantGroupId { get; set; }

        public string? RestaurantGroupName { get; set; }

        public string? RestaurantGroupLegalName { get; set; }

        public string? RestaurantGroupEmail { get; set; }

        public string? BranchName { get; set; }

        public int CancellationWindowMinutes { get; set; } = 60;

        public int ReservationPreBlockMinutes { get; set; } = 60;

        public int TableTurnoverBufferMinutes { get; set; } = 15;

        public int NoShowGraceMinutes { get; set; } = 15;

        public int PaymentHoldMinutes { get; set; } = 15;

        public int RestaurantResponseMinutes { get; set; } = 15;

        public decimal? ServiceFeePercent { get; set; }

        public int? StaffSettlementPeriod { get; set; }

        public string? TimeZone { get; set; }
        public int? ReportDayStartHour { get; set; }
        [System.Text.Json.Serialization.JsonNumberHandling(System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString)]
        public long? ExpectedReportDayVersion { get; set; }

        public List<RestaurantWorkingHourDto> WorkingHours { get; set; } = [];

        public List<int>? FileIds { get; set; }

    }
}
