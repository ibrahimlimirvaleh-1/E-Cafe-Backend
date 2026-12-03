using ECafe.Application;
using ECafe.Application.Common.Audit;
using ECafe.Application.DTOs.Auth;
using ECafe.Application.Repository;
using ECafe.Application.Repositories.User;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Services;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services.Auth.Concrete;
using ECafe.Application.Services.Localization;
using ECafe.Domain.Entities;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using OtpNet;
using Xunit;

namespace ECafe.Tests;

public sealed class MfaCredentialServiceTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void EnrollmentPreservesProtectionPurposeAndDeviceBinding()
    {
        var protection = new EphemeralDataProtectionProvider();
        var service = new MfaCredentialService(protection);
        var credential = new UserMfa();
        var enrollment = service.CreateEnrollment(credential, "admin@example.test", "device", 7, Now);
        Assert.Equal(Now.AddMinutes(10), enrollment.ExpiresAt);
        Assert.Equal(enrollment.ExpiresAt, credential.PendingExpiresAt);
        Assert.Equal("device", credential.PendingSessionId);
        Assert.Equal(7, credential.PendingSessionVersion);
        Assert.Null(credential.EnabledAt);
        Assert.Equal(enrollment.SharedKey, protection.CreateProtector("ECafe.AdminMfa.Secret.v1")
            .Unprotect(credential.PendingProtectedSecret!));
        Assert.Contains(Uri.EscapeDataString("ECafe:admin@example.test"), enrollment.AuthenticatorUri);
        Assert.Contains("secret=" + enrollment.SharedKey, enrollment.AuthenticatorUri);
    }

    [Fact]
    public void ConfirmationConsumesInitialStepAndClearsPendingSecret()
    {
        var service = new MfaCredentialService(new EphemeralDataProtectionProvider());
        var credential = new UserMfa();
        var enrollment = service.CreateEnrollment(credential, "admin@example.test", "device", 7, Now);
        var pending = credential.PendingProtectedSecret;
        Assert.False(service.TryActivatePendingSecret(credential, "invalid", Now));
        Assert.Equal(pending, credential.PendingProtectedSecret);
        Assert.Null(credential.EnabledAt);
        var code = Code(enrollment.SharedKey);
        Assert.True(service.TryActivatePendingSecret(credential, code, Now));
        Assert.Equal(pending, credential.ProtectedSecret);
        Assert.Null(credential.PendingProtectedSecret);
        Assert.Null(credential.PendingExpiresAt);
        Assert.Null(credential.PendingSessionId);
        Assert.Equal(Now, credential.EnabledAt);
        Assert.Equal(MfaVerificationKind.Invalid, service.VerifyLoginCode(credential, code, Now));
    }

    [Fact]
    public void LoginConsumesRecoveryButAuthenticatorOnlyOperationRejectsIt()
    {
        var (service, credential) = Enrolled();
        var recovery = service.ReplaceRecoveryCodes(credential)[0];
        Assert.Equal(10, service.CountRecoveryCodes(credential));
        Assert.False(service.TryUseAuthenticatorCode(credential, recovery, Now));
        Assert.Equal(10, service.CountRecoveryCodes(credential));
        Assert.Equal(MfaVerificationKind.Recovery, service.VerifyLoginCode(credential, recovery.ToLowerInvariant(), Now));
        Assert.Equal(9, service.CountRecoveryCodes(credential));
        Assert.Equal(MfaVerificationKind.Invalid, service.VerifyLoginCode(credential, recovery, Now));
        Assert.Equal(9, service.CountRecoveryCodes(credential));
    }

    [Fact]
    public void RecoveryCannotBeUsedWithoutAnActiveProtectedSecret()
    {
        var service = new MfaCredentialService(new EphemeralDataProtectionProvider());
        var credential = new UserMfa();
        var recovery = service.ReplaceRecoveryCodes(credential)[0];
        Assert.Equal(MfaVerificationKind.Invalid, service.VerifyLoginCode(credential, recovery, Now));
        Assert.Equal(10, service.CountRecoveryCodes(credential));
    }

    [Fact]
    public void ReplacementStoresOnlyNewHashesAndInvalidatesOldCodes()
    {
        var (service, credential) = Enrolled();
        var old = service.ReplaceRecoveryCodes(credential)[0];
        var replacements = service.ReplaceRecoveryCodes(credential);
        Assert.Equal(10, replacements.Distinct().Count());
        Assert.DoesNotContain(MfaSecrets.Hash(old), credential.RecoveryCodeHashes);
        Assert.All(replacements, code => Assert.DoesNotContain(code, credential.RecoveryCodeHashes));
        Assert.Equal(MfaVerificationKind.Invalid, service.VerifyLoginCode(credential, old, Now));
        Assert.Equal(MfaVerificationKind.Recovery, service.VerifyLoginCode(credential, replacements[0], Now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("12345")]
    [InlineData("1234567")]
    public void InvalidInputDoesNotMutateCredentialState(string? code)
    {
        var (service, credential) = Enrolled();
        service.ReplaceRecoveryCodes(credential);
        var hashes = credential.RecoveryCodeHashes;
        var step = credential.LastUsedStep;
        Assert.Equal(MfaVerificationKind.Invalid, service.VerifyLoginCode(credential, code!, Now));
        Assert.Equal(hashes, credential.RecoveryCodeHashes);
        Assert.Equal(step, credential.LastUsedStep);
    }

    [Fact]
    public async Task NotificationStagesAuditAndLocalizedEmailWithoutSavingOrCommitting()
    {
        var audit = new Mock<IBaseRepository<AuditLog>>();
        var emails = new Mock<IEmailOutboxService>();
        var service = new MfaSecurityNotifier(audit.Object, emails.Object, new TranslationBootstrap());
        var user = new User { Id = 1001, Name = "Mfa", Surname = "Test", Email = "mfa@example.test", PreferredLanguage = "az" };
        await service.RecordChangeAsync(user, AuditActions.MfaEnabled, Now);
        audit.Verify(x => x.Add(It.Is<AuditLog>(record => record.UserId == 1001 && record.Action == AuditActions.MfaEnabled
            && record.EntityName == AuditEntityTypes.User && record.EntityId == 1001 && record.OccurredAt == Now)), Times.Once);
        emails.Verify(x => x.EnqueueEmailAsync(user.Email, "Mfa Test", It.IsAny<string>(), It.IsAny<string>(),
            "User", 1001, AuditEntityTypes.User, 1001), Times.Once);
        audit.Verify(x => x.SaveChangesAsync(), Times.Never);
        Assert.Equal(0, user.SessionVersion);
    }

    [Fact]
    public void ApplicationRegistersMfaResponsibilitiesAsScopedServices()
    {
        var services = new ServiceCollection();
        services.AddApplication();
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddSingleton(Mock.Of<IBaseRepository<AuditLog>>());
        services.AddSingleton(Mock.Of<IEmailOutboxService>());
        services.AddSingleton(Mock.Of<IUserRepository>());
        services.AddSingleton(Mock.Of<IUserRefreshTokenRepository>());
        services.AddSingleton(Mock.Of<IHttpContextAccessor>());
        using var provider = services.BuildServiceProvider();
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        Assert.IsType<MfaCredentialService>(first.ServiceProvider.GetRequiredService<IMfaCredentialService>());
        Assert.IsType<MfaSecurityNotifier>(first.ServiceProvider.GetRequiredService<IMfaSecurityNotifier>());
        Assert.IsType<MfaSessionGuard>(first.ServiceProvider.GetRequiredService<IMfaSessionGuard>());
        Assert.Same(first.ServiceProvider.GetRequiredService<IMfaCredentialService>(), first.ServiceProvider.GetRequiredService<IMfaCredentialService>());
        Assert.Same(first.ServiceProvider.GetRequiredService<IMfaSecurityNotifier>(), first.ServiceProvider.GetRequiredService<IMfaSecurityNotifier>());
        Assert.NotSame(first.ServiceProvider.GetRequiredService<IMfaCredentialService>(), second.ServiceProvider.GetRequiredService<IMfaCredentialService>());
        Assert.NotSame(first.ServiceProvider.GetRequiredService<IMfaSecurityNotifier>(), second.ServiceProvider.GetRequiredService<IMfaSecurityNotifier>());
        Assert.Same(first.ServiceProvider.GetRequiredService<IMfaSessionGuard>(), first.ServiceProvider.GetRequiredService<IMfaSessionGuard>());
        Assert.NotSame(first.ServiceProvider.GetRequiredService<IMfaSessionGuard>(), second.ServiceProvider.GetRequiredService<IMfaSessionGuard>());
    }

    /// <summary>Birdefelik kodun tekrar yoxlanmasi ucun yalniz sintetik sifreli MFA qeydini hazirlayir.</summary>
    private static (MfaCredentialService Service, UserMfa Credential) Enrolled()
    {
        var protection = new EphemeralDataProtectionProvider();
        return (new(protection), new() { ProtectedSecret = protection.CreateProtector("ECafe.AdminMfa.Secret.v1")
            .Protect(MfaSecrets.CreateSecret()), EnabledAt = Now });
    }

    /// <summary>Yalniz test saatinin RFC TOTP kodunu hesablayir; canli sirr yoxdur.</summary>
    private static string Code(string secret) => new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp(Now);
}
