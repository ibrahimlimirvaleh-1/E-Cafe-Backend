namespace ECafe.Application.DTOs.SiteAppearance;

public sealed record SiteHolidayValue(bool Enabled, string? PresetKey, int Revision)
{
    public static SiteHolidayValue Default { get; } = new(false, null, 0);
}
