using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.Dashboard;

public sealed record DashboardReportMonth(int Month, int? Quantity, decimal? Amount, bool Incomplete)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Coverage { get; init; }
}
