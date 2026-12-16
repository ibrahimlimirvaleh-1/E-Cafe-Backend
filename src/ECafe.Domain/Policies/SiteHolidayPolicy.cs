namespace ECafe.Domain.Policies;

public static class SiteHolidayPolicy
{
    public const int SingletonId = 1;
    public static IReadOnlyList<string> PresetKeys { get; } = Array.AsReadOnly<string>([
        "newyear", "novruz", "ramazan", "qurban", "womens_day", "victory_may", "independence",
        "national_salvation", "armed_forces", "sovereignty", "independence_restoration", "victory_november",
        "flag_day", "constitution", "national_revival", "solidarity"]);

    /// <summary>Yalnız buraxılışa daxil edilmiş dəqiq açarları qəbul edir; söndürülmüş seçimdə də naməlum kod saxlanmır.</summary>
    public static bool IsValid(bool enabled, string? key)
        => key is null ? !enabled : PresetKeys.Contains(key, StringComparer.Ordinal);
}
