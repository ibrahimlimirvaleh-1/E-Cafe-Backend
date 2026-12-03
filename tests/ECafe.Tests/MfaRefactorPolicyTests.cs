using System.Security.Claims;
using System.Text.Json;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Harness = ECafe.Tests.AdminMfaTests.Harness;

namespace ECafe.Tests;

public sealed class MfaRefactorPolicyTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 14, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ValidPendingSetupIsReturnedWithoutChangingAnyState(bool replacement)
    {
        var credential = Pending(replacement);
        var snapshot = JsonSerializer.Serialize(credential);
        var result = Require(credential, replacement);
        Assert.Same(credential, result);
        Assert.Equal(snapshot, JsonSerializer.Serialize(credential));
    }

    [Theory]
    [InlineData(false, "secret")]
    [InlineData(true, "secret")]
    [InlineData(false, "expiry")]
    [InlineData(true, "expiry")]
    [InlineData(false, "boundary")]
    [InlineData(true, "boundary")]
    [InlineData(false, "device")]
    [InlineData(true, "device")]
    [InlineData(false, "version")]
    [InlineData(true, "version")]
    [InlineData(false, "attempts")]
    [InlineData(true, "attempts")]
    public void InvalidPendingBindingRejectsBothPurposesWithoutMutatingState(bool replacement, string change)
    {
        var credential = Pending(replacement);
        if (change == "secret") credential.PendingProtectedSecret = null;
        if (change == "expiry") credential.PendingExpiresAt = null;
        if (change == "boundary") credential.PendingExpiresAt = Now;
        if (change == "device") credential.PendingSessionId = "other-device";
        if (change == "version") credential.PendingSessionVersion++;
        if (change == "attempts") credential.PendingFailedAttempts = 5;
        var snapshot = JsonSerializer.Serialize(credential);
        Assert.Equal(ErrorCode.MfaChallengeInvalid, Assert.Throws<BusinessRuleException>(() => Require(credential, replacement)).Code);
        Assert.Equal(snapshot, JsonSerializer.Serialize(credential));
    }

    [Fact]
    public void EnrollmentCannotActivateAnExistingFactorOrReplacement()
    {
        Assert.Equal(ErrorCode.MfaChallengeInvalid, Assert.Throws<BusinessRuleException>(() => Require(null, false)).Code);
        var replacement = Pending(true);
        Assert.Equal(ErrorCode.MfaAlreadyEnabled, Assert.Throws<BusinessRuleException>(() => Require(replacement, false)).Code);
        replacement.EnabledAt = null;
        Assert.Equal(ErrorCode.MfaChallengeInvalid, Assert.Throws<BusinessRuleException>(() => Require(replacement, false)).Code);
    }

    [Fact]
    public void ReplacementRequiresOriginalAuthorizationDeadlineAndActiveExistingFactor()
    {
        Assert.Equal(ErrorCode.MfaChallengeInvalid, Assert.Throws<BusinessRuleException>(() => Require(null, true)).Code);
        var credential = Pending(true);
        Assert.Throws<BusinessRuleException>(() => MfaPendingSetupPolicy.RequireReplacement(credential, null, "device", 7, Now));
        Assert.Throws<BusinessRuleException>(() => MfaPendingSetupPolicy.RequireReplacement(credential, Now.AddMinutes(6), "device", 7, Now));
        credential.EnabledAt = null;
        Assert.Throws<BusinessRuleException>(() => Require(credential, true));
        credential.EnabledAt = Now;
        credential.PendingIsReplacement = false;
        Assert.Throws<BusinessRuleException>(() => Require(credential, true));
    }

    [Fact]
    public async Task SessionGuardReadsDatabaseProofWithoutSavingOrRevokingAnything()
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        Assert.Same(h.User, await h.Guard.RequireCurrentAdminAsync());
        var token = await h.Db.UserRefreshTokens.SingleAsync();
        Assert.False(await h.Guard.IsVerifiedAsync(h.User.Id, token.SessionId));
        Assert.Null(await h.Guard.FindRecoveryAuthorizationAsync(h.User.Id));
        token.MfaVerified = true;
        token.MfaRecoveryAuthorizationExpiresAt = h.Clock.GetUtcNow().UtcDateTime.AddMinutes(5);
        await h.Db.SaveChangesAsync();
        Assert.Same(token, await h.Guard.RequireRecoveryAuthorizationAsync(h.User.Id));
        Assert.True(await h.Guard.IsVerifiedAsync(h.User.Id, token.SessionId));
        Assert.False(h.Db.ChangeTracker.HasChanges());
        Assert.Null(token.RevokedAt);
        Assert.Null(token.MfaRecoveryAuthorizationUsedAt);
        Assert.Equal(0, h.User.SessionVersion);
    }

    [Theory]
    [InlineData("0", "device", "0")]
    [InlineData("-1", "device", "0")]
    [InlineData("1001", "", "0")]
    [InlineData("1001", Harness.Session, "not-an-integer")]
    [InlineData("1001", Harness.Session, "1")]
    public async Task SessionGuardCannotTrustInvalidPrincipalClaims(string userId, string sessionId, string version)
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        h.Http.User = new(new ClaimsIdentity([new("userId", userId), new("sessionId", sessionId), new("sessionVersion", version)], "test"));
        Assert.Equal(ErrorCode.SessionInvalid, (await Assert.ThrowsAsync<UnauthorizedException>(() => h.Guard.RequireCurrentAdminAsync())).Code);
        Assert.False(h.Db.ChangeTracker.HasChanges());
    }

    /// <summary>Her iki meqsed ucun eyni sintetik sirr, cihaz ve versiya bagini hazirlayir.</summary>
    private static UserMfa Pending(bool replacement) => new()
    {
        UserId = 1001, ProtectedSecret = replacement ? "synthetic-protected-active" : null,
        EnabledAt = replacement ? Now.AddDays(-1) : null,
        PendingProtectedSecret = "synthetic-protected-pending", PendingExpiresAt = Now.AddMinutes(5),
        PendingSessionId = "device", PendingSessionVersion = 7, PendingIsReplacement = replacement,
        PendingFailedAttempts = 1, FailedAttempts = 2
    };

    /// <summary>Policy-ni eyni sabit saat, cihaz ve versiya ile isledir; testde DB ve xarici servis yoxdur.</summary>
    private static UserMfa Require(UserMfa? credential, bool replacement)
        => replacement ? MfaPendingSetupPolicy.RequireReplacement(credential, credential?.PendingExpiresAt, "device", 7, Now)
            : MfaPendingSetupPolicy.RequireEnrollment(credential, "device", 7, Now);
}
