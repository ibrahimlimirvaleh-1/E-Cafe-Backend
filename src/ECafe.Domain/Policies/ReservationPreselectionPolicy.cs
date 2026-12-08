using ECafe.Domain.Exceptions;

namespace ECafe.Domain.Policies;

public static class ReservationPreselectionPolicy
{
    // Saxlanma, versiya/tarixce ve raziliqli Order kecidi hele movcud deyil; konfiqurasiya bunlari hazir ede bilmez.
    public static bool Ready => false;
    public static bool ExistingSelectionSupported => false;
    public static IReadOnlyList<string> Blockers { get; } = Array.AsReadOnly(new[]
    {
        "selectionStorage", "selectionRevisionAndHistory", "arrivalConsentAndOrderConversion"
    });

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
