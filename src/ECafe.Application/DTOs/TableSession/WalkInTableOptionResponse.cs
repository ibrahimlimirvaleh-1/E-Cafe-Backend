namespace ECafe.Application.DTOs.TableSession;

public sealed class WalkInTableOptionResponse
{
    public int TableId { get; init; }
    public int TableNo { get; init; }
    public string? TableName { get; init; }
    public int Capacity { get; init; }
    public DateTimeOffset MustVacateAt { get; init; }
    public string TimeZone { get; init; } = null!;
}
