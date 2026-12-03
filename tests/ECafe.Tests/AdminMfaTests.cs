using System.Security.Claims;
using AutoMapper;
using ECafe.Api.Controllers;
using ECafe.Api.Middlewares;
using ECafe.Application.DTOs.Auth;
using ECafe.Application.Mappings;
using ECafe.Application.Repositories.File;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services;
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
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using OtpNet;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using ECafe.Application.Features.Commands.Auth.Login;
using Xunit;

namespace ECafe.Tests;

public sealed class AdminMfaTests
{
    [Fact]
    public void TotpUsesStandardVectorAndRejectsReplayedStep()
    {
        const string secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        var time = DateTime.UnixEpoch.AddSeconds(59);
        Assert.True(MfaSecrets.VerifyTotp(secret, "287082", time, -1, out var step));
        Assert.Equal(1, step);
        Assert.False(MfaSecrets.VerifyTotp(secret, "287082", time, step, out _));
        Assert.False(MfaSecrets.VerifyTotp(secret, "287082", time.AddMinutes(5), -1, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abcdef")]
    [InlineData("12345")]
    [InlineData("1234567")]
    public void InvalidTotpShapeIsRejected(string code)
        => Assert.False(MfaSecrets.VerifyTotp(MfaSecrets.CreateSecret(), code, DateTime.UtcNow, -1, out _));

    [Fact]
    public void RecoveryCodesAreIndependentHighEntropyValuesAndOnlyHashesAreStored()
    {
        var codes = MfaSecrets.CreateRecoveryCodes();
        Assert.Equal(10, codes.Distinct().Count());
        Assert.All(codes, code =>
        {
            Assert.Equal(32, code.Length);
            Assert.True(MfaSecrets.MatchesHash(MfaSecrets.Hash(code), code));
            Assert.False(MfaSecrets.MatchesHash(MfaSecrets.Hash(code), code + "0"));
        });
    }

    [Fact]
    public async Task CustomerLoginIsUnchangedEvenWhenAdminEnforcementIsRequired()
    {
        await using var h = await Harness.CreateAsync(role: RoleCode.Customer, required: true);
        var result = await h.LoginAsync();
        Assert.False(result.MfaRequired);
        Assert.False(string.IsNullOrEmpty(result.AccessToken));
        Assert.Single(await h.Db.UserRefreshTokens.Where(x => x.SessionId != Harness.Session).ToListAsync());
    }

    [Fact]
    public async Task EnrolledAdminPasswordCreatesChallengeButNoSessionOrSuccessRecord()
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        var result = await h.LoginAsync();
        Assert.True(result.MfaRequired);
        Assert.Null(result.AccessToken);
        Assert.Null(result.RefreshToken);
        Assert.Equal(64, result.ChallengeToken!.Length);
        Assert.Single(await h.Db.UserRefreshTokens.ToListAsync());
        Assert.NotEqual(result.ChallengeToken, (await h.Db.UserMfa.SingleAsync()).ChallengeHash);
        h.Attempts.Verify(x => x.RecordSuccessAsync(It.IsAny<User>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task UnenrolledAdminIsBlockedOnlyAfterExplicitRolloutEnforcement()
    {
        await using var h = await Harness.CreateAsync(required: true);
        await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.ForbiddenException>(() => h.LoginAsync());
        Assert.Single(await h.Db.UserRefreshTokens.ToListAsync());
    }

    [Fact]
    public async Task WrongPasswordNeverCreatesChallenge()
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        await Assert.ThrowsAsync<UnauthorizedException>(() => h.Auth.LoginAsync(new() { Email = h.User.Email, Password = "wrong" }));
        Assert.Null((await h.Db.UserMfa.SingleAsync()).ChallengeHash);
    }

    [Fact]
    public async Task CorrectCodeCreatesVerifiedSessionAndChallengeCannotBeReused()
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        var login = await h.LoginAsync();
        var result = await h.Auth.VerifyMfaAsync(new() { ChallengeToken = login.ChallengeToken!, Code = h.Code });
        Assert.False(string.IsNullOrEmpty(result.AccessToken));
        Assert.True((await h.Db.UserRefreshTokens.SingleAsync(x => x.SessionId != Harness.Session)).MfaVerified);
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Auth.VerifyMfaAsync(new() { ChallengeToken = login.ChallengeToken!, Code = h.Code }));
        var second = await h.LoginAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Auth.VerifyMfaAsync(new() { ChallengeToken = second.ChallengeToken!, Code = h.Code }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExpiredOrVersionChangedChallengeCannotCreateSession(bool expired)
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        var login = await h.LoginAsync();
        if (expired) h.Clock.Advance(TimeSpan.FromMinutes(6));
        else h.User.SessionVersion++;
        await h.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Auth.VerifyMfaAsync(new() { ChallengeToken = login.ChallengeToken!, Code = h.Code }));
        Assert.Single(await h.Db.UserRefreshTokens.ToListAsync());
    }

    [Fact]
    public async Task FiveWrongCodesInvalidateChallengeAndPersistAccountFailureRecords()
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        var login = await h.LoginAsync();
        for (var i = 0; i < 5; i++)
            await Assert.ThrowsAsync<BusinessRuleException>(() => h.Auth.VerifyMfaAsync(new() { ChallengeToken = login.ChallengeToken!, Code = "abcdef" }));
        Assert.Null((await h.Db.UserMfa.SingleAsync()).ChallengeHash);
        h.Attempts.Verify(x => x.RecordFailureAsync(h.User, h.User.Email, "MfaInvalidCode"), Times.Exactly(5));
    }

    [Fact]
    public async Task RecoveryCodeWorksOnceAcrossDifferentChallenges()
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        var credential = await h.Db.UserMfa.SingleAsync();
        var recovery = MfaSecrets.CreateRecoveryCodes()[0];
        credential.RecoveryCodeHashes = System.Text.Json.JsonSerializer.Serialize(new[] { MfaSecrets.Hash(recovery) });
        await h.Db.SaveChangesAsync();
        var login = await h.LoginAsync();
        await h.Auth.VerifyMfaAsync(new() { ChallengeToken = login.ChallengeToken!, Code = recovery.ToLowerInvariant() });
        Assert.Equal("[]", credential.RecoveryCodeHashes);
        var second = await h.LoginAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Auth.VerifyMfaAsync(new() { ChallengeToken = second.ChallengeToken!, Code = recovery }));
    }

    [Fact]
    public async Task EnrollmentProtectsSecretAndConfirmationRevokesEveryOldSession()
    {
        await using var h = await Harness.CreateAsync();
        var setup = await h.Mfa.BeginEnrollmentAsync(new() { CurrentPassword = Harness.Password });
        var credential = await h.Db.UserMfa.SingleAsync();
        Assert.NotEqual(setup.SharedKey, credential.PendingProtectedSecret);
        Assert.Contains("otpauth://totp/", setup.AuthenticatorUri);
        var code = new Totp(Base32Encoding.ToBytes(setup.SharedKey)).ComputeTotp(h.Clock.GetUtcNow().UtcDateTime);
        var response = await h.Mfa.ConfirmEnrollmentAsync(new() { Code = code });
        Assert.Equal(10, response.RecoveryCodes.Count);
        Assert.All(response.RecoveryCodes, value => Assert.DoesNotContain(value, credential.RecoveryCodeHashes));
        Assert.Null(credential.PendingProtectedSecret);
        Assert.Equal(1, h.User.SessionVersion);
        Assert.All(await h.Db.UserRefreshTokens.ToListAsync(), token => Assert.NotNull(token.RevokedAt));
        h.Sessions.Verify(x => x.InvalidateAsync(h.User.Id), Times.Once);
        Assert.Single(await h.Db.AuditLogs.ToListAsync());
    }

    [Fact]
    public async Task PendingEnrollmentCannotBeConfirmedFromAnotherSession()
    {
        await using var h = await Harness.CreateAsync();
        var setup = await h.Mfa.BeginEnrollmentAsync(new() { CurrentPassword = Harness.Password });
        h.Db.UserRefreshTokens.Add(new() { UserId = h.User.Id, SessionId = "other-device", TokenHash = "other-hash", ExpiresAt = DateTime.UtcNow.AddDays(1) });
        await h.Db.SaveChangesAsync();
        h.Http.User = Harness.Principal("other-device");
        var code = new Totp(Base32Encoding.ToBytes(setup.SharedKey)).ComputeTotp(h.Clock.GetUtcNow().UtcDateTime);
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Mfa.ConfirmEnrollmentAsync(new() { Code = code }));
        Assert.Null((await h.Db.UserMfa.SingleAsync()).EnabledAt);
    }

    [Fact]
    public async Task CustomerCannotEnrollAndWrongPasswordCannotExposeSecret()
    {
        await using var customer = await Harness.CreateAsync(role: RoleCode.Customer);
        await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.ForbiddenException>(() => customer.Mfa.BeginEnrollmentAsync(new() { CurrentPassword = Harness.Password }));
        await using var admin = await Harness.CreateAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(() => admin.Mfa.BeginEnrollmentAsync(new() { CurrentPassword = "wrong" }));
        Assert.Empty(await admin.Db.UserMfa.ToListAsync());
    }

    [Fact]
    public async Task ExistingPasswordOnlyRefreshCannotBypassEnabledMfa()
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        await Assert.ThrowsAsync<UnauthorizedException>(() => h.Auth.RefreshAsync(new() { RefreshToken = Harness.Refresh }));
    }

    [Fact]
    public async Task VerifiedRefreshPreservesMfaProofOnRotatedToken()
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        (await h.Db.UserRefreshTokens.SingleAsync()).MfaVerified = true;
        await h.Db.SaveChangesAsync();
        var result = await h.Auth.RefreshAsync(new() { RefreshToken = Harness.Refresh });
        Assert.False(string.IsNullOrWhiteSpace(result.AccessToken));
        Assert.True((await h.Db.UserRefreshTokens.SingleAsync(x => x.RevokedAt == null)).MfaVerified);
    }

    [Fact]
    public async Task MandatoryMfaMiddlewareBlocksBusinessAndHubButNotEnrollmentOrCustomer()
    {
        var service = new Mock<IMfaService>();
        var options = Options.Create(new MfaOptions { RequireForSuperAdmins = true });
        var reached = 0;
        var middleware = new AdminMfaMiddleware(_ => { reached++; return Task.CompletedTask; });
        var context = new DefaultHttpContext { User = Harness.Principal() };
        foreach (var path in new[] { "/api/v1/dashboard/platform", "/hubs/user-events" })
        {
            context.Request.Path = path;
            await Assert.ThrowsAsync<UnauthorizedException>(() => middleware.InvokeAsync(context, service.Object, options));
        }
        context.Request.Path = "/api/v1/user/mfa/enrollment";
        await middleware.InvokeAsync(context, service.Object, options);
        context.User = Harness.Principal(role: RoleCode.Customer);
        context.Request.Path = "/api/v1/dashboard/platform";
        await middleware.InvokeAsync(context, service.Object, options);
        Assert.Equal(2, reached);
    }

    [Fact]
    public async Task WebVerificationReturnsOnlyAccessTokenAndHttpOnlyCookie()
    {
        var service = new Mock<IAuthService>();
        service.Setup(x => x.VerifyMfaAsync(It.IsAny<MfaVerifyRequestDto>())).ReturnsAsync(new AuthResponseDto
            { AccessToken = "test-only-access", RefreshToken = "test-only-refresh" });
        var environment = new Mock<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>();
        environment.SetupGet(x => x.EnvironmentName).Returns("Production");
        var controller = new AuthController(new ConfigurationBuilder().Build(), environment.Object)
            { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        var response = Assert.IsType<OkObjectResult>(await controller.VerifyMfa(new(), service.Object));
        var json = System.Text.Json.JsonSerializer.Serialize(response.Value);
        Assert.DoesNotContain("test-only-refresh", json);
        var cookie = controller.Response.Headers.SetCookie.ToString();
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PasswordStageCannotMintWebOrNativeCookiesAndTokens(bool native)
    {
        var mediator = new Mock<IMediator>();
        mediator.Setup(x => x.Send(It.IsAny<LoginUserCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthResponseDto { MfaRequired = true, ChallengeToken = new string('A', 64), ExpiresAt = DateTime.UtcNow.AddMinutes(5) });
        using var provider = new ServiceCollection().AddSingleton(mediator.Object).BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = provider };
        http.Request.Scheme = "https";
        var controllerContext = new ControllerContext { HttpContext = http };
        IActionResult result;
        if (native) result = await new MobileAuthController { ControllerContext = controllerContext }.Login(new()
            { Email = "mfa@example.test", Password = "test-password" });
        else result = await new AuthController(new ConfigurationBuilder().Build(), Mock.Of<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>())
            { ControllerContext = controllerContext }.Login(new() { Email = "mfa@example.test", Password = "test-password" });
        var value = Assert.IsType<OkObjectResult>(result).Value;
        var json = System.Text.Json.JsonSerializer.SerializeToElement(value, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.True(json.GetProperty("mfaRequired").GetBoolean());
        Assert.False(json.TryGetProperty("accessToken", out var access) && access.ValueKind == System.Text.Json.JsonValueKind.String);
        Assert.False(json.TryGetProperty("refreshToken", out var refresh) && refresh.ValueKind == System.Text.Json.JsonValueKind.String);
        Assert.False(http.Response.Headers.ContainsKey("Set-Cookie"));
    }

    [Fact]
    public async Task RecoveryReplacementRequiresFreshTotpAndRevokesOldCodesAndSessions()
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        var credential = await h.Db.UserMfa.SingleAsync();
        var old = MfaSecrets.CreateRecoveryCodes()[0];
        credential.RecoveryCodeHashes = System.Text.Json.JsonSerializer.Serialize(new[] { MfaSecrets.Hash(old) });
        await h.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Mfa.RegenerateRecoveryCodesAsync(new()
            { CurrentPassword = Harness.Password, Code = old }));
        var result = await h.Mfa.RegenerateRecoveryCodesAsync(new() { CurrentPassword = Harness.Password, Code = h.Code });
        Assert.Equal(10, result.RecoveryCodes.Count);
        Assert.DoesNotContain(MfaSecrets.Hash(old), credential.RecoveryCodeHashes);
        Assert.Equal(1, h.User.SessionVersion);
        Assert.All(await h.Db.UserRefreshTokens.ToListAsync(), token => Assert.NotNull(token.RevokedAt));
    }

    [Fact]
    public async Task EnrolledSecretCannotBeReplacedWithPasswordAlone()
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Mfa.BeginEnrollmentAsync(new() { CurrentPassword = Harness.Password }));
        Assert.Null((await h.Db.UserMfa.SingleAsync()).PendingProtectedSecret);
    }

    [Fact]
    public async Task ExpiredEnrollmentIsRejectedAndDoesNotEnableMfa()
    {
        await using var h = await Harness.CreateAsync();
        var setup = await h.Mfa.BeginEnrollmentAsync(new() { CurrentPassword = Harness.Password });
        h.Clock.Advance(TimeSpan.FromMinutes(11));
        var code = new Totp(Base32Encoding.ToBytes(setup.SharedKey)).ComputeTotp(h.Clock.GetUtcNow().UtcDateTime);
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Mfa.ConfirmEnrollmentAsync(new() { Code = code }));
        Assert.Null((await h.Db.UserMfa.SingleAsync()).EnabledAt);
    }

    [Fact]
    public async Task RedisFailureCannotTurnOffMfaVerificationOrReuseProtection()
    {
        await using var h = await Harness.CreateAsync(enrolled: true);
        h.Sessions.Setup(x => x.GetAsync(It.IsAny<int>())).ThrowsAsync(new IOException("Synthetic Redis failure"));
        var login = await h.LoginAsync();
        await h.Auth.VerifyMfaAsync(new() { ChallengeToken = login.ChallengeToken!, Code = h.Code });
        await Assert.ThrowsAsync<BusinessRuleException>(() => h.Auth.VerifyMfaAsync(new() { ChallengeToken = login.ChallengeToken!, Code = h.Code }));
        h.Sessions.Verify(x => x.GetAsync(It.IsAny<int>()), Times.Never);
    }

    [Theory]
    [InlineData("az")]
    [InlineData("en")]
    [InlineData("ru")]
    public void MfaMessagesAreAvailableInEverySupportedLanguage(string language)
    {
        var messages = new ECafe.Application.Services.Localization.TranslationBootstrap().Snapshot.ForLanguage(language).Messages;
        Assert.True(messages.Count(x => x.Key.StartsWith("ui.mfa.", StringComparison.Ordinal)) >= 43);
        Assert.Contains("api.error.MfaInvalidCode", messages.Keys);
        Assert.Contains("email.mfa.changedBody", messages.Keys);
    }

    internal sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        /// <summary>Muddet testleri ucun real gozlemeden sintetik saati ireli cekir.</summary>
        public void Advance(TimeSpan duration) => now += duration;
    }

    internal sealed class Harness : IAsyncDisposable
    {
        public const string Password = "mfa-test-password";
        public const string Session = "mfa-test-device";
        public const string Refresh = "mfa-test-refresh-not-live";
        public ECafeDbContext Db { get; }
        public User User { get; private set; } = null!;
        public TestClock Clock { get; } = new();
        public DefaultHttpContext Http { get; } = new() { User = Principal() };
        public Mock<ILoginAttemptService> Attempts { get; } = new();
        public Mock<IUserSessionStateCache> Sessions { get; } = new();
        public MfaManager Mfa { get; }
        public MfaSessionGuard Guard { get; }
        public AuthManager Auth { get; }
        public string Secret { get; } = MfaSecrets.CreateSecret();
        public string Code => new Totp(Base32Encoding.ToBytes(Secret)).ComputeTotp(Clock.GetUtcNow().UtcDateTime);
        private readonly IDataProtectionProvider protection = new EphemeralDataProtectionProvider();

        /// <summary>Unit test ucun real query/repository mentiqini saxlayir, yalniz transaction kilidini mock edir.</summary>
        private Harness()
        {
            Db = new(new DbContextOptionsBuilder<ECafeDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            var users = new UserRepository(Db);
            var tokens = new Mock<IUserRefreshTokenRepository>();
            tokens.Setup(x => x.Query(It.IsAny<System.Linq.Expressions.Expression<Func<UserRefreshToken, bool>>?>()))
                .Returns((System.Linq.Expressions.Expression<Func<UserRefreshToken, bool>>? predicate) => predicate == null
                    ? Db.UserRefreshTokens : Db.UserRefreshTokens.Where(predicate));
            tokens.Setup(x => x.QueryTracked(It.IsAny<System.Linq.Expressions.Expression<Func<UserRefreshToken, bool>>?>()))
                .Returns((System.Linq.Expressions.Expression<Func<UserRefreshToken, bool>>? predicate) => predicate == null
                    ? Db.UserRefreshTokens : Db.UserRefreshTokens.Where(predicate));
            tokens.Setup(x => x.GetActiveByUserIdTrackedAsync(It.IsAny<int>(), It.IsAny<DateTime>()))
                .Returns((int id, DateTime now) => Db.UserRefreshTokens.Where(x => x.UserId == id && x.RevokedAt == null && x.ExpiresAt > now).ToListAsync());
            tokens.Setup(x => x.GetUserIdByTokenHashAsync(It.IsAny<string>()))
                .Returns((string hash) => Db.UserRefreshTokens.Where(x => x.TokenHash == hash).Select(x => (int?)x.UserId).SingleOrDefaultAsync());
            tokens.Setup(x => x.GetByTokenHashTrackedAsync(It.IsAny<string>()))
                .Returns((string hash) => Db.UserRefreshTokens.Include(x => x.User).ThenInclude(x => x.Role).SingleOrDefaultAsync(x => x.TokenHash == hash));
            tokens.Setup(x => x.Add(It.IsAny<UserRefreshToken>())).Returns(async (UserRefreshToken token) => (await Db.UserRefreshTokens.AddAsync(token)).Entity);
            tokens.Setup(x => x.SaveChangesAsync()).Returns(() => Db.SaveChangesAsync());
            var transactions = Mock.Of<IApplicationDbTransactionFactory>(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())
                == Task.FromResult(Mock.Of<IApplicationDbTransaction>()));
            var http = new Mock<IHttpContextAccessor>();
            http.SetupGet(x => x.HttpContext).Returns(() => Http);
            Guard = new(users, tokens.Object, http.Object, Clock);
            Mfa = new(new BaseRepository<UserMfa>(Db), tokens.Object, transactions, Attempts.Object,
                Sessions.Object, Guard, Options.Create(options), Clock, new MfaCredentialService(protection),
                new MfaSecurityNotifier(new BaseRepository<Domain.Entities.AuditLog>(Db), Mock.Of<IEmailOutboxService>(),
                    new ECafe.Application.Services.Localization.TranslationBootstrap()));
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                { ["Jwt:Key"] = "only-a-test-signing-key-not-for-production-123456789", ["Jwt:Issuer"] = "test", ["Jwt:Audience"] = "test" }).Build();
            var mapper = new MapperConfiguration(c => c.AddProfile<AuthProfile>(), NullLoggerFactory.Instance).CreateMapper();
            Auth = new(http.Object, mapper, configuration, users, tokens.Object, new JwtManager(http.Object, mapper, configuration),
                Mock.Of<IMinioService>(), Mock.Of<IFileRepository>(), Attempts.Object, Mock.Of<IEmailOutboxService>(),
                Mock.Of<ICriticalEventReporter>(), transactions, Sessions.Object, Mfa);
        }

        private readonly MfaOptions options = new();

        /// <summary>Sintetik hesab ve cihaz sessiyasi yaradir; hec bir canli etimadname istifade olunmur.</summary>
        public static async Task<Harness> CreateAsync(RoleCode role = RoleCode.SuperAdmin, bool enrolled = false, bool required = false)
        {
            var h = new Harness();
            h.options.RequireForSuperAdmins = required;
            await h.Db.Database.EnsureCreatedAsync();
            h.User = new User { Id = 1001, Name = "Mfa", Surname = "Test", Email = "mfa@example.test", Phone = "1001",
                Password = BCrypt.Net.BCrypt.HashPassword(Password, 4), PasswordSetAt = DateTime.UtcNow,
                RoleId = (int)role, IsActive = true };
            h.Db.Users.Add(h.User);
            h.Db.UserRefreshTokens.Add(new() { UserId = 1001, SessionId = Session, TokenHash = MfaSecrets.Hash(Refresh), ExpiresAt = DateTime.UtcNow.AddDays(1) });
            if (enrolled) h.Db.UserMfa.Add(new() { UserId = 1001, EnabledAt = DateTime.UtcNow,
                ProtectedSecret = h.protection.CreateProtector("ECafe.AdminMfa.Secret.v1").Protect(h.Secret) });
            await h.Db.SaveChangesAsync();
            h.Http.User = Principal(role: role);
            return h;
        }

        /// <summary>API principalini test ucun cari cihaz, versiya ve rolla yaradir.</summary>
        public static ClaimsPrincipal Principal(string session = Session, RoleCode role = RoleCode.SuperAdmin)
            => new(new ClaimsIdentity([new("userId", "1001"), new("sessionId", session), new("sessionVersion", "0"),
                new(ClaimTypes.Role, ((int)role).ToString())], "test"));

        /// <summary>Giris yoxlamalarinda yalniz sintetik test parolunu gonderir.</summary>
        public Task<AuthResponseDto> LoginAsync() => Auth.LoginAsync(new() { Email = User.Email, Password = Password });

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }
}
