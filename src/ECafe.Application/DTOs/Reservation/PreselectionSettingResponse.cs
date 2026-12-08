namespace ECafe.Application.DTOs.Reservation;

public sealed record PreselectionSettingResponse(int RestaurantId, bool Enabled, long Version, bool Ready,
    bool CanEnable, bool CanCreateSelection, bool ExistingSelectionSupported,
    string? UnavailableReasonCode, IReadOnlyList<string> Blockers);
