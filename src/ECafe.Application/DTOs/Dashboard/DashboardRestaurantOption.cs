using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.Dashboard;

public sealed record DashboardRestaurantOption(int Id, string Name, string? BranchName, string TimeZone,
    int ReportDayStartHour = 0, [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long ReportDayVersion = 1);
