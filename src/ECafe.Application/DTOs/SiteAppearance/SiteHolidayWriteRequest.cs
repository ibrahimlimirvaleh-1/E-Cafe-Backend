using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.SiteAppearance;

public sealed record SiteHolidayWriteRequest(
    [property: JsonRequired] bool Enabled,
    [property: JsonRequired] string? PresetKey,
    [property: JsonRequired] int ExpectedRevision);
