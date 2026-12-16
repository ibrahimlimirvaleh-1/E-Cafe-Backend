namespace ECafe.Application.DTOs.SiteAppearance;

public sealed record SiteHolidayPublicResponse(bool Enabled, string? PresetKey, int? Revision, string Freshness);
