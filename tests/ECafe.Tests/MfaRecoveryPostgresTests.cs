using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Auth;
using ECafe.Application.Services;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services.Auth.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Options;
using Moq;
using OtpNet;
using Xunit;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task RecoveryParallelBeginReturnsSamePendingSecretWithoutExtendingDeadline()
    {
        await using var fixture = await Database.CreateAsync();
        var clock = new AdminMfaTests.TestClock();
        var login = await RecoveryLoginAsync(fixture, clock);
        var barrier = new SaveBarrier();
        var first = BeginAsync(barrier);
        await barrier.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var second = BeginAsync(null);
        await Task.Delay(150);
        Assert.False(second.IsCompleted);
        barrier.Release.TrySetResult();
        var results = await Task.WhenAll(first, second);
        Assert.Equal(results[0], results[1]);
        await using var verify = fixture.Context();
        var token = await verify.UserRefreshTokens.SingleAsync(x => x.SessionId == login.SessionId);
        Assert.Equal(token.MfaRecoveryAuthorizationExpiresAt, results[0].ExpiresAt);
        Assert.Null(token.MfaRecoveryAuthorizationUsedAt);
        Assert.Equal(login.OldSecret, MfaTestProtection.CreateProtector("ECafe.AdminMfa.Secret.v1")
            .Unprotect((await verify.UserMfa.SingleAsync()).ProtectedSecret!));

        // Birinci yaradan sorqu commit edenecen ikinci baglanti gozleyir ve eyni QR-i resume edir.
        async Task<MfaEnrollmentDto> BeginAsync(Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor? interceptor)
        {
            await using var db = fixture.Context(interceptor);
            return await MfaServices(db, clock, session: login.SessionId).Mfa.BeginReplacementAsync(new() { CurrentPassword = "test-password" });
        }
    }

    [StockPostgresFact]
    public async Task RecoveryParallelConfirmationReplacesExactlyOnceAndClosesRealtimeSessions()
    {
        await using var fixture = await Database.CreateAsync();
        var clock = new AdminMfaTests.TestClock();
        var login = await RecoveryLoginAsync(fixture, clock);
        MfaEnrollmentDto setup;
        await using (var db = fixture.Context()) setup = await MfaServices(db, clock, session: login.SessionId).Mfa
            .BeginReplacementAsync(new() { CurrentPassword = "test-password" });
        var barrier = new SaveBarrier();
        var sessions = new Mock<IUserSessionStateCache>();
        var first = ConfirmAsync(barrier);
        await barrier.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var second = ConfirmAsync(null);
        await Task.Delay(150);
        Assert.False(second.IsCompleted);
        barrier.Release.TrySetResult();
        var results = await Task.WhenAll(first, second);
        Assert.Single(results, x => x);
        await using var verify = fixture.Context();
        Assert.Single(await verify.AuditLogs.Where(x => x.Action == AuditActions.MfaAuthenticatorReplaced).ToListAsync());
        Assert.Equal(1, (await verify.Users.SingleAsync(x => x.Id == 1001)).SessionVersion);
        Assert.All(await verify.UserRefreshTokens.ToListAsync(), x => Assert.NotNull(x.RevokedAt));
        Assert.NotNull((await verify.UserRefreshTokens.SingleAsync(x => x.SessionId == login.SessionId)).MfaRecoveryAuthorizationUsedAt);
        Assert.False(await new DatabaseRealtimeSessionValidator(verify, Options.Create(new MfaOptions()))
            .IsActiveAsync(1001, 0, login.SessionId, default));
        sessions.Verify(x => x.InvalidateAsync(1001), Times.Once);

        // Iki real baglanti eyni pending sirri tesdiq edir; ikinci user kilidinde gozlemelidir.
        async Task<bool> ConfirmAsync(Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor? interceptor)
        {
            await using var db = fixture.Context(interceptor);
            try
            {
                var result = await MfaServices(db, clock, session: login.SessionId, sessionCache: sessions.Object).Mfa
                    .ConfirmReplacementAsync(new() { Code = RecoveryTotp(setup.SharedKey, clock) });
                Assert.Equal(10, result.RecoveryCodes.Count);
                return true;
            }
            catch (UnauthorizedException) { return false; }
        }
    }

    [StockPostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecoveryFailureRollsBackFactorProofCodebookAuditAndSessionRevocation(bool outboxFailure)
    {
        await using var fixture = await Database.CreateAsync();
        var clock = new AdminMfaTests.TestClock();
        var login = await RecoveryLoginAsync(fixture, clock);
        MfaEnrollmentDto setup;
        string hashes;
        await using (var db = fixture.Context())
        {
            setup = await MfaServices(db, clock, session: login.SessionId).Mfa.BeginReplacementAsync(new() { CurrentPassword = "test-password" });
            hashes = (await db.UserMfa.SingleAsync()).RecoveryCodeHashes;
        }
        var failedEmail = new Mock<IEmailOutboxService>();
        var sessions = new Mock<IUserSessionStateCache>();
        await using (var db = fixture.Context(outboxFailure ? null : new FailingSave()))
        {
            if (outboxFailure)
            {
                // Real outbox evvel butun tracked yazilari transaction daxilinde saxlayir; sonraki xeta hamisini geri almalidir.
                var mail = EmailOutbox(db);
                failedEmail.Setup(x => x.EnqueueEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                    It.IsAny<string>(), It.IsAny<string>(), It.IsAny<long>(), It.IsAny<string>(), It.IsAny<long?>()))
                    .Returns(async (string to, string name, string subject, string body, string aggregate, long id, string? entity, long? entityId) =>
                    {
                        await mail.EnqueueEmailAsync(to, name, subject, body, aggregate, id, entity, entityId);
                        Assert.Equal(1, await db.OutboxEvents.CountAsync());
                        throw new InvalidOperationException("Synthetic replacement failure after persisted outbox");
                    });
            }
            var error = await Record.ExceptionAsync(() => MfaServices(db, clock, outboxFailure ? failedEmail.Object : null,
                login.SessionId, sessions.Object).Mfa.ConfirmReplacementAsync(new() { Code = RecoveryTotp(setup.SharedKey, clock) }));
            if (outboxFailure) Assert.IsType<InvalidOperationException>(error);
            else Assert.IsType<DbUpdateException>(error);
        }
        await using (var verify = fixture.Context())
        {
            var credential = await verify.UserMfa.SingleAsync();
            Assert.Equal(login.OldSecret, MfaTestProtection.CreateProtector("ECafe.AdminMfa.Secret.v1").Unprotect(credential.ProtectedSecret!));
            Assert.NotNull(credential.PendingProtectedSecret);
            Assert.Equal(hashes, credential.RecoveryCodeHashes);
            Assert.Null((await verify.UserRefreshTokens.SingleAsync(x => x.SessionId == login.SessionId)).MfaRecoveryAuthorizationUsedAt);
            Assert.Equal(0, (await verify.Users.SingleAsync(x => x.Id == 1001)).SessionVersion);
            Assert.All(await verify.UserRefreshTokens.ToListAsync(), token => Assert.Null(token.RevokedAt));
            Assert.Empty(await verify.AuditLogs.Where(x => x.Action == AuditActions.MfaAuthenticatorReplaced).ToListAsync());
            Assert.Empty(await verify.OutboxEvents.ToListAsync());
        }
        sessions.Verify(x => x.InvalidateAsync(It.IsAny<int>()), Times.Never);
        await using var retry = fixture.Context();
        Assert.Equal(10, (await MfaServices(retry, clock, EmailOutbox(retry), session: login.SessionId).Mfa
            .ConfirmReplacementAsync(new() { Code = RecoveryTotp(setup.SharedKey, clock) })).RecoveryCodes.Count);
        Assert.Single(await retry.OutboxEvents.ToListAsync());
    }

    [StockPostgresFact]
    public async Task RecoveryRefreshBetweenBeginAndConfirmPreservesAuthorizationAndPendingSecret()
    {
        await using var fixture = await Database.CreateAsync();
        var clock = new AdminMfaTests.TestClock();
        var login = await RecoveryLoginAsync(fixture, clock);
        MfaEnrollmentDto setup;
        await using (var db = fixture.Context()) setup = await MfaServices(db, clock, session: login.SessionId).Mfa
            .BeginReplacementAsync(new() { CurrentPassword = "test-password" });
        clock.Advance(TimeSpan.FromMinutes(2));
        await using (var db = fixture.Context()) await MfaServices(db, clock, session: login.SessionId).Auth
            .RefreshAsync(new() { RefreshToken = login.Refresh });
        await using var verify = fixture.Context();
        var service = MfaServices(verify, clock, session: login.SessionId).Mfa;
        Assert.Equal(setup, await service.BeginReplacementAsync(new() { CurrentPassword = "test-password" }));
        Assert.Equal(setup.ExpiresAt, (await service.GetStatusAsync()).RecoveryAuthorizationExpiresAt);
        Assert.Equal(10, (await service.ConfirmReplacementAsync(new() { Code = RecoveryTotp(setup.SharedKey, clock) })).RecoveryCodes.Count);
    }

    [StockPostgresFact]
    public async Task RecoveryParallelWrongCodesRespectPendingAttemptLimit()
    {
        await using var fixture = await Database.CreateAsync();
        var clock = new AdminMfaTests.TestClock();
        var login = await RecoveryLoginAsync(fixture, clock);
        await using (var db = fixture.Context()) await MfaServices(db, clock, session: login.SessionId).Mfa
            .BeginReplacementAsync(new() { CurrentPassword = "test-password" });
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var db = fixture.Context();
            return await Assert.ThrowsAsync<BusinessRuleException>(() => MfaServices(db, clock, session: login.SessionId).Mfa
                .ConfirmReplacementAsync(new() { Code = "wrong" }));
        }));
        Assert.Equal(5, results.Count(x => x.Code == ErrorCode.MfaInvalidCode));
        Assert.Equal(3, results.Count(x => x.Code == ErrorCode.MfaChallengeInvalid));
        await using var verify = fixture.Context();
        Assert.Equal(5, (await verify.UserMfa.SingleAsync()).PendingFailedAttempts);
        Assert.All(await verify.UserRefreshTokens.ToListAsync(), x => Assert.Null(x.RevokedAt));
    }

    [StockPostgresFact]
    public async Task RecoveryMigrationDoesNotGrantLegacySessionsOrChangeExistingFactor()
    {
        await using var fixture = await Database.CreateAsync();
        var secret = MfaSecrets.CreateSecret();
        await SeedMfaAdminAsync(fixture, secret);
        await using var db = fixture.Context();
        var existing = await db.UserMfa.SingleAsync();
        existing.PendingProtectedSecret = existing.ProtectedSecret;
        existing.FailedAttempts = 3;
        existing.PendingFailedAttempts = 3;
        await db.SaveChangesAsync();
        var migrations = db.GetService<IMigrationsAssembly>();
        var migration = migrations.CreateMigration(migrations.Migrations.Single(x => x.Key.EndsWith("_MfaAuthenticatorRecovery", StringComparison.Ordinal)).Value,
            db.Database.ProviderName!);
        var sql = db.GetService<IMigrationsSqlGenerator>();
        foreach (var command in sql.Generate(migration.DownOperations)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in sql.Generate(migration.UpOperations)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        db.ChangeTracker.Clear();
        Assert.All(await db.UserRefreshTokens.ToListAsync(), token => Assert.Null(token.MfaRecoveryAuthorizationExpiresAt));
        var credential = await db.UserMfa.SingleAsync();
        Assert.False(credential.PendingIsReplacement);
        Assert.Equal(3, credential.PendingFailedAttempts);
        Assert.NotNull(credential.EnabledAt);
        Assert.Equal(secret, MfaTestProtection.CreateProtector("ECafe.AdminMfa.Secret.v1").Unprotect(credential.ProtectedSecret!));
        Assert.False(db.Database.HasPendingModelChanges());
    }

    /// <summary>Yalniz GUID-li lokal test bazasinda birdefelik kodla girir ve yaranmis cihaz ailesini qaytarir.</summary>
    private static async Task<(string SessionId, string Refresh, string OldSecret)> RecoveryLoginAsync(Database fixture, TimeProvider clock)
    {
        var secret = MfaSecrets.CreateSecret();
        var recovery = MfaSecrets.CreateRecoveryCodes()[0];
        await SeedMfaAdminAsync(fixture, secret, recovery);
        await using var db = fixture.Context();
        var services = MfaServices(db, clock);
        var login = await services.Auth.LoginAsync(new() { Email = "test1001@example.test", Password = "test-password" });
        var response = await services.Auth.VerifyMfaAsync(new() { ChallengeToken = login.ChallengeToken!, Code = recovery });
        var token = await db.UserRefreshTokens.SingleAsync(x => x.TokenHash == MfaSecrets.Hash(response.RefreshToken));
        return (token.SessionId, response.RefreshToken, secret);
    }

    /// <summary>Yeni Authenticator sirrinin kodunu yalniz test saatina gore hesablayir.</summary>
    private static string RecoveryTotp(string secret, TimeProvider clock)
        => new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp(clock.GetUtcNow().UtcDateTime);
}
