using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities;

public sealed class UserMfa : AuditableSoftDeletableEntity<int>
{
    public int UserId { get; set; }
    public string? ProtectedSecret { get; set; }
    public DateTime? EnabledAt { get; set; }
    public long LastUsedStep { get; set; } = -1;
    public string RecoveryCodeHashes { get; set; } = "[]";
    public string? PendingProtectedSecret { get; set; }
    public DateTime? PendingExpiresAt { get; set; }
    public string? PendingSessionId { get; set; }
    public int PendingSessionVersion { get; set; }
    public bool PendingIsReplacement { get; set; }
    public int PendingFailedAttempts { get; set; }
    public string? ChallengeHash { get; set; }
    public DateTime? ChallengeExpiresAt { get; set; }
    public int ChallengeSessionVersion { get; set; }
    public int FailedAttempts { get; set; }
}
