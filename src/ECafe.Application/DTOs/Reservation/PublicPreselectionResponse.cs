namespace ECafe.Application.DTOs.Reservation;

public sealed record PublicPreselectionResponse(int RestaurantId, bool Enabled, bool Ready,
    bool CanCreateSelection, bool ExistingSelectionSupported, string? UnavailableReasonCode);
