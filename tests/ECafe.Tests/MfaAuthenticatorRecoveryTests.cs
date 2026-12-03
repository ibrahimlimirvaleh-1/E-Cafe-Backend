using ECafe.Api.Controllers;
using ECafe.Api.Security;
using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Auth;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services.Auth.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Moq;
using OtpNet;
using Xunit;
using Harness = ECafe.Tests.AdminMfaTests.Harness;

namespace ECafe.Tests;

public sealed class MfaAuthenticatorRecoveryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyRecoveryLoginGrantsShortDeviceBoundAuthorization(bool recovery)
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        var token = await SignInAsync(h, recovery);
        var status = await h.Mfa.GetStatusAsync();
        Assert.Equal(recovery, status.CanReplaceAuthenticator);
        Assert.Equal(recovery ? h.Clock.GetUtcNow().UtcDateTime.AddMinutes(5) : (DateTime?)null,
            token.MfaRecoveryAuthorizationExpiresAt);
        Assert.Equal(token.MfaRecoveryAuthorizationExpiresAt, status.RecoveryAuthorizationExpiresAt);
        Assert.True(status.Enabled);
        Assert.True(status.Required);
        if (!recovery) await Assert.ThrowsAsync<BusinessRuleException>(() => h.Mfa.BeginReplacementAsync(new() { CurrentPassword = Harness.Password }));
    }

    [Fact]
    public async Task PasswordOnlyAdminAndCustomerCannotReplaceAuthenticator()
    {
        await using var h = await Harness.CreateAsync();
        Assert.False((await h.Mfa.GetStatusAsync()).CanReplaceAuthenticator);
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Mfa.BeginReplacementAsync(new() { CurrentPassword = Harness.Password }));
        await using var customer = await Harness.CreateAsync(role: RoleCode.Customer);
        Assert.False((await customer.LoginAsync()).MfaRequired);
        await Assert.ThrowsAsync<ForbiddenException>(() => customer.Mfa.BeginReplacementAsync(new() { CurrentPassword = Harness.Password }));
    }

    [Fact]
    public async Task LastRecoveryCodeCanReplacePhoneWithoutConsumingAnotherCode()
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        var token = await SignInAsync(h, true);
        var credential = await h.Db.UserMfa.SingleAsync();
        var original = credential.ProtectedSecret;
        Assert.Equal(0, (await h.Mfa.GetStatusAsync()).RecoveryCodesRemaining);
        var setup = await h.Mfa.BeginReplacementAsync(new() { CurrentPassword = Harness.Password });
        Assert.Equal(original, credential.ProtectedSecret);
        Assert.Equal(token.MfaRecoveryAuthorizationExpiresAt, setup.ExpiresAt);
        Assert.True(credential.PendingIsReplacement);
        Assert.NotEqual(setup.SharedKey, credential.PendingProtectedSecret);
        Assert.NotEqual(h.Secret, setup.SharedKey);
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Mfa.ConfirmEnrollmentAsync(new() { Code = Code(h, setup.SharedKey) }));
        var result = await h.Mfa.ConfirmReplacementAsync(new() { Code = Code(h, setup.SharedKey) });
        Assert.Equal(10, result.RecoveryCodes.Distinct().Count());
        Assert.NotEqual(original, credential.ProtectedSecret);
        Assert.Null(credential.PendingProtectedSecret);
        Assert.False(credential.PendingIsReplacement);
        Assert.NotNull(token.MfaRecoveryAuthorizationUsedAt);
        Assert.Equal(1, h.User.SessionVersion);
        Assert.All(await h.Db.UserRefreshTokens.ToListAsync(), x => Assert.NotNull(x.RevokedAt));
        Assert.All(result.RecoveryCodes, code => Assert.DoesNotContain(code, credential.RecoveryCodeHashes));
        Assert.Single(await h.Db.AuditLogs.Where(x => x.Action == AuditActions.MfaAuthenticatorReplaced).ToListAsync());
        h.Sessions.Verify(x => x.InvalidateAsync(h.User.Id), Times.Once);
        await Assert.ThrowsAsync<UnauthorizedException>(() => h.Mfa.ConfirmReplacementAsync(new() { Code = Code(h, setup.SharedKey) }));
        // Kohne telefon kodu yenilenmis aktiv sirr ucun artiq gecerli deyil; yeni telefon yeni addimda girir.
        h.Clock.Advance(TimeSpan.FromMinutes(1));
        var challenge = await h.LoginAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Auth.VerifyMfaAsync(new() { ChallengeToken = challenge.ChallengeToken!, Code = h.Code }));
        var signedIn = await h.Auth.VerifyMfaAsync(new() { ChallengeToken = challenge.ChallengeToken!, Code = Code(h, setup.SharedKey) });
        Assert.NotEmpty(signedIn.AccessToken);
    }

    [Fact]
    public async Task RefreshAndResumeKeepOriginalDeadlineSecretAndFailedAttempts()
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        var token = await SignInAsync(h, true);
        var first = await h.Mfa.BeginReplacementAsync(new() { CurrentPassword = Harness.Password });
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Mfa.ConfirmReplacementAsync(new() { Code = "wrong" }));
        var credential = await h.Db.UserMfa.SingleAsync();
        Assert.Equal(1, credential.PendingFailedAttempts);
        h.Clock.Advance(TimeSpan.FromMinutes(1));
        // Rotasiya ucun real tokenin aciq deyerini yalniz testdeki giris cavabindan aliriq.
        var raw = lastRefresh!;
        await h.Auth.RefreshAsync(new() { RefreshToken = raw });
        var rotated = await h.Db.UserRefreshTokens.SingleAsync(x => x.SessionId == token.SessionId && x.RevokedAt == null);
        Assert.Equal(token.MfaRecoveryAuthorizationExpiresAt, rotated.MfaRecoveryAuthorizationExpiresAt);
        var resumed = await h.Mfa.BeginReplacementAsync(new() { CurrentPassword = Harness.Password });
        Assert.Equal(first, resumed);
        Assert.Equal(1, credential.PendingFailedAttempts);
        h.Clock.Advance(TimeSpan.FromMinutes(4));
        Assert.False((await h.Mfa.GetStatusAsync()).CanReplaceAuthenticator);
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Mfa.BeginReplacementAsync(new() { CurrentPassword = Harness.Password }));
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Mfa.ConfirmReplacementAsync(new() { Code = Code(h, first.SharedKey) }));
        Assert.Null(rotated.MfaRecoveryAuthorizationUsedAt);
    }

    [Theory]
    [InlineData("other-device")]
    [InlineData("revoked")]
    [InlineData("version")]
    [InlineData("inactive")]
    [InlineData("role")]
    [InlineData("used")]
    [InlineData("expired-session")]
    [InlineData("no-proof")]
    public async Task ReplacementRechecksAllSessionAndAuthorizationGuards(string change)
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        var token = await SignInAsync(h, true);
        var setup = await h.Mfa.BeginReplacementAsync(new() { CurrentPassword = Harness.Password });
        var original = (await h.Db.UserMfa.SingleAsync()).ProtectedSecret;
        if (change == "other-device") h.Http.User = Harness.Principal();
        if (change == "revoked") token.RevokedAt = h.Clock.GetUtcNow().UtcDateTime;
        if (change == "version") h.User.SessionVersion++;
        if (change == "inactive") h.User.IsActive = false;
        if (change == "role") h.User.RoleId = (int)RoleCode.Customer;
        if (change == "used") token.MfaRecoveryAuthorizationUsedAt = h.Clock.GetUtcNow().UtcDateTime;
        if (change == "expired-session") token.ExpiresAt = h.Clock.GetUtcNow().UtcDateTime;
        if (change == "no-proof") token.MfaRecoveryAuthorizationExpiresAt = null;
        await h.Db.SaveChangesAsync();
        var error = await Record.ExceptionAsync(() => h.Mfa.ConfirmReplacementAsync(new() { Code = Code(h, setup.SharedKey) }));
        if (change == "role") Assert.IsType<ForbiddenException>(error);
        else if (change is "other-device" or "used" or "no-proof")
            Assert.Equal(ErrorCode.MfaRecoveryAuthorizationInvalid, Assert.IsType<BusinessRuleException>(error).Code);
        else Assert.Equal(ErrorCode.SessionInvalid, Assert.IsType<UnauthorizedException>(error).Code);
        Assert.Equal(original, (await h.Db.UserMfa.SingleAsync()).ProtectedSecret);
        Assert.Empty(await h.Db.AuditLogs.Where(x => x.Action == AuditActions.MfaAuthenticatorReplaced).ToListAsync());
    }

    [Fact]
    public async Task PendingReplacementCannotBeOverwrittenByOtherRecoverySession()
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        var first = await SignInAsync(h, true);
        var setup = await h.Mfa.BeginReplacementAsync(new() { CurrentPassword = Harness.Password });
        await SignInAsync(h, true);
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Mfa.BeginReplacementAsync(new() { CurrentPassword = Harness.Password }));
        h.Http.User = Harness.Principal(first.SessionId);
        Assert.Equal(setup, await h.Mfa.BeginReplacementAsync(new() { CurrentPassword = Harness.Password }));
    }

    [Fact]
    public async Task WrongPasswordAndOtpPreserveOldFactorAndDoNotResetCounters()
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        var token = await SignInAsync(h, true);
        var credential = await h.Db.UserMfa.SingleAsync();
        var original = credential.ProtectedSecret;
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Mfa.BeginReplacementAsync(new() { CurrentPassword = "wrong" }));
        Assert.Null(credential.PendingProtectedSecret);
        await h.Mfa.BeginReplacementAsync(new() { CurrentPassword = Harness.Password });
        for (var index = 0; index < 5; index++)
            await Assert.ThrowsAsync<BusinessRuleException>(() => h.Mfa.ConfirmReplacementAsync(new() { Code = "invalid" }));
        Assert.Equal(5, credential.PendingFailedAttempts);
        await h.LoginAsync();
        Assert.Equal(5, credential.PendingFailedAttempts);
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Mfa.BeginReplacementAsync(new() { CurrentPassword = Harness.Password }));
        Assert.Equal(original, credential.ProtectedSecret);
        Assert.Null(token.MfaRecoveryAuthorizationUsedAt);
        Assert.Null(token.RevokedAt);
        h.Attempts.Verify(x => x.RecordFailureAsync(h.User, h.User.Email, "MfaInvalidCode"), Times.Exactly(5));
        // Baglanmamis kohne telefonun faktoru yeni telefon tamamlanmayinca isleyir.
        var login = await h.LoginAsync();
        Assert.NotEmpty((await h.Auth.VerifyMfaAsync(new() { ChallengeToken = login.ChallengeToken!, Code = h.Code })).AccessToken);
    }

    [Fact]
    public async Task ReplacementHonorsAccountLockoutBeforeCreatingPendingSecret()
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        await SignInAsync(h, true);
        h.Attempts.Setup(x => x.EnsureNotLockedOutAsync(h.User.Email)).ThrowsAsync(new BusinessRuleException(ErrorCode.AccountTemporarilyLocked));
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Mfa.BeginReplacementAsync(new() { CurrentPassword = Harness.Password }));
        Assert.Null((await h.Db.UserMfa.SingleAsync()).PendingProtectedSecret);
    }

    [Fact]
    public async Task RefreshNeverResurrectsConsumedRecoveryAuthorization()
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        var token = await SignInAsync(h, true);
        token.MfaRecoveryAuthorizationUsedAt = h.Clock.GetUtcNow().UtcDateTime;
        await h.Db.SaveChangesAsync();
        await h.Auth.RefreshAsync(new() { RefreshToken = lastRefresh! });
        var rotated = await h.Db.UserRefreshTokens.SingleAsync(x => x.SessionId == token.SessionId && x.RevokedAt == null);
        Assert.Equal(token.MfaRecoveryAuthorizationUsedAt, rotated.MfaRecoveryAuthorizationUsedAt);
        Assert.Equal(token.MfaRecoveryAuthorizationExpiresAt, rotated.MfaRecoveryAuthorizationExpiresAt);
        Assert.False((await h.Mfa.GetStatusAsync()).CanReplaceAuthenticator);
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Mfa.BeginReplacementAsync(new() { CurrentPassword = Harness.Password }));
    }

    [Fact]
    public async Task ReplacementInvalidatesUnusedOldRecoveryBookAndAcceptsNewBookOnce()
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        await SignInAsync(h, true, recoveryCodeCount: 2);
        var old = lastRecoveryCodes[1];
        var setup = await h.Mfa.BeginReplacementAsync(new() { CurrentPassword = Harness.Password });
        var result = await h.Mfa.ConfirmReplacementAsync(new() { Code = Code(h, setup.SharedKey) });
        var login = await h.LoginAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Auth.VerifyMfaAsync(new() { ChallengeToken = login.ChallengeToken!, Code = old }));
        Assert.NotEmpty((await h.Auth.VerifyMfaAsync(new() { ChallengeToken = login.ChallengeToken!, Code = result.RecoveryCodes[0] })).AccessToken);
        login = await h.LoginAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Auth.VerifyMfaAsync(new() { ChallengeToken = login.ChallengeToken!, Code = result.RecoveryCodes[0] }));
    }

    [Theory]
    [InlineData("az")]
    [InlineData("en")]
    [InlineData("ru")]
    public void RecoveryMessagesArePublishedForEverySupportedLanguage(string language)
    {
        var messages = new ECafe.Application.Services.Localization.TranslationBootstrap().Snapshot.ForLanguage(language).Messages;
        Assert.Equal(10, messages.Keys.Count(x => x.StartsWith("ui.mfaReplacement.", StringComparison.Ordinal)));
        Assert.Contains("api.error.MfaRecoveryAuthorizationInvalid", messages.Keys);
    }

    [Fact]
    public void ReplacementEndpointsKeepAuthorizationNoStoreAndRateLimits()
    {
        var controller = typeof(MfaController);
        Assert.Equal("1", controller.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single().Roles);
        Assert.True(controller.GetCustomAttributes(typeof(ResponseCacheAttribute), true).Cast<ResponseCacheAttribute>().Single().NoStore);
        foreach (var name in new[] { nameof(MfaController.BeginReplacement), nameof(MfaController.ConfirmReplacement) })
            Assert.Equal(RateLimitPolicyNames.AuthLogin, controller.GetMethod(name)!.GetCustomAttributes(typeof(EnableRateLimitingAttribute), true)
                .Cast<EnableRateLimitingAttribute>().Single().PolicyName);
    }

    private string? lastRefresh;
    private IReadOnlyList<string> lastRecoveryCodes = [];

    /// <summary>Yalniz sintetik hesabin MFA girisini tamamlayir; cari HTTP principalini yaranmis cihaz sessiyasina kecirir.</summary>
    private async Task<UserRefreshToken> SignInAsync(Harness h, bool recovery, int recoveryCodeCount = 1)
    {
        var code = h.Code;
        if (recovery)
        {
            lastRecoveryCodes = MfaSecrets.CreateRecoveryCodes().Take(recoveryCodeCount).ToArray();
            code = lastRecoveryCodes[0];
            (await h.Db.UserMfa.SingleAsync()).RecoveryCodeHashes = System.Text.Json.JsonSerializer.Serialize(lastRecoveryCodes.Select(MfaSecrets.Hash));
            await h.Db.SaveChangesAsync();
        }
        var login = await h.LoginAsync();
        var response = await h.Auth.VerifyMfaAsync(new() { ChallengeToken = login.ChallengeToken!, Code = code });
        lastRefresh = response.RefreshToken;
        var token = await h.Db.UserRefreshTokens.SingleAsync(x => x.TokenHash == MfaSecrets.Hash(response.RefreshToken));
        h.Http.User = Harness.Principal(token.SessionId);
        return token;
    }

    /// <summary>Yeni telefonun kodunu sintetik saat ve test sirri ile hesablayir; real sirr isledilmir.</summary>
    private static string Code(Harness h, string secret)
        => new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp(h.Clock.GetUtcNow().UtcDateTime);
}
