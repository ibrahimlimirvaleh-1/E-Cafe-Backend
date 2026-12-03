using AutoMapper;
using ECafe.Application.DTOs.Auth;
using ECafe.Application.Mappings;
using ECafe.Application.Repositories.File;
using ECafe.Application.Services;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services.Auth.Concrete;
using ECafe.Application.Services.Jwt.Concrete;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Application.Services.Monitoring.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Infrastructure.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using OtpNet;
using Xunit;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    private static readonly IDataProtectionProvider MfaTestProtection = new EphemeralDataProtectionProvider();

    [StockPostgresFact]
    public async Task MfaMigrationPreservesExistingRefreshRowsAndMatchesModel()
    {
        await using var fixture = await Database.CreateAsync();
        await using var db = fixture.Context();
        var migrations = db.GetService<IMigrationsAssembly>();
        var changes = migrations.Migrations.Where(x => x.Key.EndsWith("_AdminMfa", StringComparison.Ordinal)
            || x.Key.EndsWith("_MfaAuthenticatorRecovery", StringComparison.Ordinal)).OrderBy(x => x.Key)
            .Select(x => migrations.CreateMigration(x.Value, db.Database.ProviderName!)).ToArray();
        var sql = db.GetService<IMigrationsSqlGenerator>();
        // Yalniz bu GUID-li yeni test bazasinda MFA migration-inin Down/Up emrlerini yoxlayir.
        foreach (var migration in changes.Reverse())
            foreach (var command in sql.Generate(migration.DownOperations)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var migration in changes)
            foreach (var command in sql.Generate(migration.UpOperations)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        Assert.Equal(2, await db.UserRefreshTokens.CountAsync());
        Assert.All(await db.UserRefreshTokens.ToListAsync(), token => Assert.False(token.MfaVerified));
        Assert.Empty(await db.UserMfa.ToListAsync());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [StockPostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MfaParallelVerificationCreatesExactlyOneSession(bool recovery)
    {
        await using var fixture = await Database.CreateAsync();
        var clock = new AdminMfaTests.TestClock();
        var secret = MfaSecrets.CreateSecret();
        var code = recovery ? MfaSecrets.CreateRecoveryCodes()[0]
            : new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp(clock.GetUtcNow().UtcDateTime);
        await SeedMfaAdminAsync(fixture, secret, recovery ? code : null);
        string challenge;
        await using (var db = fixture.Context()) challenge = (await MfaServices(db, clock).Auth.LoginAsync(new()
            { Email = "test1001@example.test", Password = "test-password" })).ChallengeToken!;
        var barrier = new SaveBarrier();
        var first = VerifyAsync(barrier);
        await barrier.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var second = VerifyAsync(null);
        await Task.Delay(150);
        Assert.False(second.IsCompleted);
        barrier.Release.TrySetResult();
        var results = await Task.WhenAll(first, second);
        Assert.Equal(1, results.Count(x => x));
        await using var verify = fixture.Context();
        Assert.Single(await verify.UserRefreshTokens.Where(x => x.MfaVerified).ToListAsync());
        Assert.Null((await verify.UserMfa.SingleAsync()).ChallengeHash);

        // Her paralel sorqu oz baglantisi ve real user kilidi ile eyni challenge-i tesdiq edir.
        async Task<bool> VerifyAsync(Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor? interceptor)
        {
            await using var db = fixture.Context(interceptor);
            try
            {
                await MfaServices(db, clock).Auth.VerifyMfaAsync(new() { ChallengeToken = challenge, Code = code });
                return true;
            }
            catch (BusinessRuleException) { return false; }
        }
    }

    [StockPostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MfaTokenWriteFailureRollsBackCodeConsumptionAndAllowsSafeRetry(bool recovery)
    {
        await using var fixture = await Database.CreateAsync();
        var clock = new AdminMfaTests.TestClock();
        var secret = MfaSecrets.CreateSecret();
        var code = recovery ? MfaSecrets.CreateRecoveryCodes()[0]
            : new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp(clock.GetUtcNow().UtcDateTime);
        await SeedMfaAdminAsync(fixture, secret, recovery ? code : null);
        string challenge;
        await using (var db = fixture.Context()) challenge = (await MfaServices(db, clock).Auth.LoginAsync(new()
            { Email = "test1001@example.test", Password = "test-password" })).ChallengeToken!;
        await using (var db = fixture.Context(new FailingSave()))
            await Assert.ThrowsAsync<DbUpdateException>(() => MfaServices(db, clock).Auth.VerifyMfaAsync(new()
                { ChallengeToken = challenge, Code = code }));
        await using (var verify = fixture.Context())
        {
            var credential = await verify.UserMfa.SingleAsync();
            Assert.NotNull(credential.ChallengeHash);
            Assert.Equal(-1, credential.LastUsedStep);
            if (recovery) Assert.Contains(MfaSecrets.Hash(code), credential.RecoveryCodeHashes);
            Assert.Empty(await verify.UserRefreshTokens.Where(x => x.MfaVerified).ToListAsync());
        }
        await using (var db = fixture.Context())
            Assert.False(string.IsNullOrEmpty((await MfaServices(db, clock).Auth.VerifyMfaAsync(new()
                { ChallengeToken = challenge, Code = code })).AccessToken));
    }

    [StockPostgresFact]
    public async Task MfaEnrollmentNotificationFailureRollsBackSecretAndRevocation()
    {
        await using var fixture = await Database.CreateAsync();
        await SeedMfaAdminAsync(fixture, secret: null);
        var clock = new AdminMfaTests.TestClock();
        MfaEnrollmentDto enrollment;
        await using (var db = fixture.Context()) enrollment = await MfaServices(db, clock).Mfa.BeginEnrollmentAsync(new()
            { CurrentPassword = "test-password" });
        var failedEmail = new Mock<IEmailOutboxService>();
        failedEmail.Setup(x => x.EnqueueEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<long>(), It.IsAny<string>(), It.IsAny<long?>()))
            .ThrowsAsync(new InvalidOperationException("Synthetic outbox test failure"));
        await using (var db = fixture.Context())
            await Assert.ThrowsAsync<InvalidOperationException>(() => MfaServices(db, clock, failedEmail.Object).Mfa.ConfirmEnrollmentAsync(new()
                { Code = new Totp(Base32Encoding.ToBytes(enrollment.SharedKey)).ComputeTotp(clock.GetUtcNow().UtcDateTime) }));
        await using var verify = fixture.Context();
        Assert.Null((await verify.UserMfa.SingleAsync()).EnabledAt);
        Assert.Equal(0, (await verify.Users.SingleAsync(x => x.Id == 1001)).SessionVersion);
        Assert.All(await verify.UserRefreshTokens.ToListAsync(), token => Assert.Null(token.RevokedAt));
    }

    [StockPostgresFact]
    public async Task MfaRealtimeDbValidationUsesProofAndDoesNotBlockCustomers()
    {
        await using var fixture = await Database.CreateAsync();
        await using var db = fixture.Context();
        var validator = new DatabaseRealtimeSessionValidator(db, Options.Create(new MfaOptions { RequireForSuperAdmins = true }));
        Assert.True(await validator.IsActiveAsync(1001, 0, Session, default));
        (await db.Users.SingleAsync(x => x.Id == 1001)).RoleId = (int)RoleCode.SuperAdmin;
        await db.SaveChangesAsync();
        Assert.False(await validator.IsActiveAsync(1001, 0, Session, default));
        (await db.UserRefreshTokens.SingleAsync(x => x.SessionId == Session)).MfaVerified = true;
        await db.SaveChangesAsync();
        Assert.True(await validator.IsActiveAsync(1001, 0, Session, default));
    }

    /// <summary>Yalniz yeni test bazasinda admin ve sifreli OTP sirri yaradir.</summary>
    private static async Task SeedMfaAdminAsync(Database fixture, string? secret, string? recovery = null)
    {
        await using var db = fixture.Context();
        (await db.Users.SingleAsync(x => x.Id == 1001)).RoleId = (int)RoleCode.SuperAdmin;
        if (secret != null) db.UserMfa.Add(new() { UserId = 1001, EnabledAt = DateTime.UtcNow,
            ProtectedSecret = MfaTestProtection.CreateProtector("ECafe.AdminMfa.Secret.v1").Protect(secret),
            RecoveryCodeHashes = recovery == null ? "[]" : System.Text.Json.JsonSerializer.Serialize(new[] { MfaSecrets.Hash(recovery) }) });
        await db.SaveChangesAsync();
    }

    /// <summary>Real repository, transaction ve user kilidini saxlayir; yalniz xarici xidmetler sintetikdir.</summary>
    private static (AuthManager Auth, MfaManager Mfa) MfaServices(ECafeDbContext db, TimeProvider clock,
        IEmailOutboxService? email = null, string? session = null, IUserSessionStateCache? sessionCache = null)
    {
        var http = new Mock<IHttpContextAccessor>();
        http.SetupGet(x => x.HttpContext).Returns(new DefaultHttpContext
            { User = AdminMfaTests.Harness.Principal(session ?? Session) });
        var users = new UserRepository(db);
        var tokens = new UserRefreshTokenRepository(db);
        var transactions = new Transactions(db);
        var attempts = Mock.Of<ILoginAttemptService>();
        var sessions = sessionCache ?? Mock.Of<IUserSessionStateCache>();
        var outbox = email ?? Mock.Of<IEmailOutboxService>();
        var mfa = new MfaManager(new BaseRepository<UserMfa>(db), tokens, transactions, attempts, sessions,
            new MfaSessionGuard(users, tokens, http.Object, clock), Options.Create(new MfaOptions()), clock, new MfaCredentialService(MfaTestProtection),
            new MfaSecurityNotifier(new BaseRepository<Domain.Entities.AuditLog>(db), outbox,
                new ECafe.Application.Services.Localization.TranslationBootstrap()));
        var mapper = new MapperConfiguration(c => c.AddProfile<AuthProfile>(), NullLoggerFactory.Instance).CreateMapper();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Jwt:Key"] = "mfa-postgres-test-signing-key-only-12345678901234567890", ["Jwt:Issuer"] = "test", ["Jwt:Audience"] = "test" }).Build();
        return (new(http.Object, mapper, configuration, users, tokens, new JwtManager(http.Object, mapper, configuration),
            Mock.Of<IMinioService>(), Mock.Of<IFileRepository>(), attempts, outbox, Mock.Of<ICriticalEventReporter>(),
            transactions, sessions, mfa), mfa);
    }
}
