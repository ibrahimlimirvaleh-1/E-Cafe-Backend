namespace ECafe.Application.DTOs.SiteAppearance;

public sealed record SiteHolidayAdminResponse(bool Enabled, string? PresetKey, int Revision, DateTimeOffset? UpdatedAt,
    IReadOnlyList<string> PresetKeys);
