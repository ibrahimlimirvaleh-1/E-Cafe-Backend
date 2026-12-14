using ECafe.Domain.Exceptions;

namespace ECafe.Domain.Policies;

public static class ReservationPreselectionPolicy
{
    // Tam A/B/C/D axini buraxilisa daxildir; restoran ayari yene ilkin false qalir.
    public static bool Ready => true;
    public static bool ExistingSelectionSupported => true;
    public static IReadOnlyList<string> Blockers { get; } = Array.Empty<string>();

    /// <summary>Istifadecinin flag-i deyil, canli ayar ve hazir axin yeni secime icaze verir.</summary>
    public static void EnsureCanCreateSelection(bool enabled)
    {
        if (!enabled) throw new BusinessRuleException(ErrorCode.PreselectionDisabled);
        if (!Ready) throw new BusinessRuleException(ErrorCode.PreselectionFlowNotReady);
    }

    /// <summary>Kohne forma yeni ayari ezmir; axin hazir olmayinca acilma redd edilir.</summary>
    public static void EnsureCanChange(bool enabled, long expectedVersion, long currentVersion)
    {
        if (expectedVersion <= 0 || currentVersion <= 0)
            throw new BusinessRuleException(ErrorCode.PreselectionRequestInvalid);
        if (expectedVersion != currentVersion)
            throw new BusinessRuleException(ErrorCode.PreselectionSettingChanged);
        if (enabled && !Ready) throw new BusinessRuleException(ErrorCode.PreselectionFlowNotReady);
    }
}
