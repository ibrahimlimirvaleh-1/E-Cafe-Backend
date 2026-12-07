namespace ECafe.Application.DTOs.Payment;

public sealed record OrderRefundCapability(
    bool CanCreate,
    bool IsTest,
    string Mode,
    string? BlockedCode,
    int ReasonMinLength,
    int ReasonMaxLength,
    int ManagerNoteMinLength,
    int ManagerNoteMaxLength,
    IReadOnlyList<string> SupportedMethods,
    bool SupportsSimulation
);
