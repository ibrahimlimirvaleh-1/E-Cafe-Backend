using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using ECafe.Api.Monitoring;
using ECafe.Api.Realtime;
using ECafe.Api.Realtime.Connections;
using ECafe.Api.Realtime.Connections.Abstract;
using ECafe.Api.Realtime.Sessions;
using ECafe.Api.Services.Realtime;
using ECafe.Application.Common.Errors;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Domain.Exceptions;
using ECafe.Shared.Diagnostics;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Sentry;
using Sentry.Extensibility;
using Sentry.Protocol.Envelopes;
using StackExchange.Redis;
using Xunit;

namespace ECafe.Tests;

public sealed class RealtimeSessionDiagnosticsTests
{
    private const string Secret = "SYNTHETIC_PRIVATE_SESSION_TEST_VALUE";
    private static readonly ErrorMessageProvider Messages = new();

    [Theory]
    [InlineData("localized-az")]
    [InlineData("localized-en")]
    [InlineData(Secret)]
    public async Task OnlyTypedExpectedRejectionBecomesPrivacySafeWarning(string message)
    {
        var error = new ExpectedSessionInvalidException(message);
        using var value = await CapturedAsync(error);
        var root = value.RootElement;
        Assert.Equal("warning", root.GetProperty("level").GetString());
        Assert.Equal("SessionInvalid", root.GetProperty("tags").GetProperty("event").GetString());
        Assert.Equal("realtime", root.GetProperty("tags").GetProperty("category").GetString());
        Assert.Equal("warning", root.GetProperty("tags").GetProperty("severity").GetString());
        Assert.Equal("ecafe-expected-session-v1", root.GetProperty("fingerprint")[0].GetString());
        Assert.DoesNotContain(Secret, root.GetRawText());
        Assert.Equal(message, error.Message);
    }

    [Theory]
    [InlineData(SentryLevel.Error)]
    [InlineData(SentryLevel.Fatal)]
    public async Task ConnectionLimitRejectionIsGroupedSeparatelyAsWarning(SentryLevel originalLevel)
    {
        var store = new Mock<IRealtimeConnectionLeaseStore>(MockBehavior.Strict);
        store.Setup(value => value.TryAcquireAsync(10, It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var filter = new RealtimeConnectionLimitFilter(store.Object, Options.Create(new RealtimeConnectionOptions()),
            TimeProvider.System, Messages, NullLogger<RealtimeConnectionLimitFilter>.Instance);
        using var closed = new CancellationTokenSource();
        var error = await Assert.ThrowsAsync<ExpectedRealtimeConnectionLimitException>(() => filter.OnConnectedAsync(
            new HubLifetimeContext(Context(closed).Object, Mock.Of<IServiceProvider>(), new UserEventsHub()),
            _ => throw new Xunit.Sdk.XunitException("Hub must not run")));
        using var captured = await CapturedAsync(error, originalLevel);
        var root = captured.RootElement;
        Assert.Equal("warning", root.GetProperty("level").GetString());
        Assert.Equal(nameof(ErrorCode.RealtimeConnectionLimitExceeded), root.GetProperty("tags").GetProperty("event").GetString());
        Assert.Equal("ecafe-expected-connection-limit-v1", root.GetProperty("fingerprint")[0].GetString());
        store.Verify(value => value.ReleaseAsync(It.IsAny<int>(), It.IsAny<string>()), Times.Never);
    }

    [Theory]
    [InlineData("plain-hub")]
    [InlineData("plain-capacity")]
    [InlineData("wrapped-rejection")]
    [InlineData("wrapped-capacity")]
    [InlineData("mixed-aggregate")]
    [InlineData("db")]
    [InlineData("redis")]
    [InlineData("timeout")]
    public async Task UnknownWrappersAndRealFailuresRemainErrors(string kind)
    {
        Exception error = kind switch
        {
            "plain-hub" => new HubException(Messages.GetMessage(ErrorCode.SessionInvalid)),
            "plain-capacity" => new HubException(Messages.GetMessage(ErrorCode.RealtimeConnectionLimitExceeded)),
            "wrapped-rejection" => new InvalidOperationException(Secret, new ExpectedSessionInvalidException("rejected")),
            "wrapped-capacity" => new InvalidOperationException(Secret, new ExpectedRealtimeConnectionLimitException("rejected")),
            "mixed-aggregate" => new AggregateException(new ExpectedSessionInvalidException("rejected"), new TimeoutException(Secret)),
            _ => new HubException(Messages.GetMessage(ErrorCode.RealtimeTemporarilyUnavailable),
                new RealtimeSessionValidationException(Failure(kind)))
        };
        using var value = await CapturedAsync(error);
        var text = value.RootElement.GetRawText();
        Assert.Equal("error", value.RootElement.GetProperty("level").GetString());
        Assert.DoesNotContain(Secret, text);
        if (kind is "db" or "redis" or "timeout") Assert.Contains(Failure(kind).GetType().Name, text);
    }

    [Fact]
    public void SerializedTypeNameCannotForgeExpectedRejection()
    {
        var json = JsonSerializer.SerializeToElement(new { level = "error", exception = new { values = new[] {
            new { type = typeof(ExpectedSessionInvalidException).FullName, value = Secret } } } });
        var value = SentryPrivacy.FilterEvent(SentryEvent.FromJson(json));
        Assert.NotNull(value);
        Assert.Equal(SentryLevel.Error, value.Level);
    }

    [Fact]
    public async Task RealFatalFailureRetainsItsSeverity()
    {
        using var captured = await CapturedAsync(new TimeoutException(Secret), SentryLevel.Fatal);
        Assert.Equal("fatal", captured.RootElement.GetProperty("level").GetString());
        Assert.Contains(nameof(TimeoutException), captured.RootElement.GetRawText());
    }

    [Fact]
    public async Task InactiveSessionStillAbortsAndNeverEntersHub()
    {
        var validator = Validator(false);
        await using var services = Services(validator.Object);
        using var closed = new CancellationTokenSource();
        var context = Context(closed);
        var registry = services.GetRequiredService<RealtimeSessionRegistry>();
        var filter = new RealtimeSessionFilter(registry, Messages);
        var invoked = false;
        var error = await Assert.ThrowsAsync<ExpectedSessionInvalidException>(() => filter.OnConnectedAsync(
            new HubLifetimeContext(context.Object, services, new UserEventsHub()), _ => { invoked = true; return Task.CompletedTask; }));
        Assert.False(invoked);
        Assert.True(closed.IsCancellationRequested);
        Assert.False(await registry.ValidateAsync("socket-a", CancellationToken.None));
        Assert.Equal(Messages.GetMessage(ErrorCode.SessionInvalid), error.Message);
    }

    [Theory]
    [InlineData("db")]
    [InlineData("redis")]
    [InlineData("timeout")]
    public async Task AdmissionFailureIsNotReportedAsInvalidSessionAndReleasesRegistration(string kind)
    {
        var validator = Validator(true);
        validator.Setup(value => value.IsActiveAsync(10, 7, "device-a", It.IsAny<CancellationToken>())).ThrowsAsync(Failure(kind));
        await using var services = Services(validator.Object);
        using var closed = new CancellationTokenSource();
        var context = Context(closed);
        var registry = services.GetRequiredService<RealtimeSessionRegistry>();
        var filter = new RealtimeSessionFilter(registry, Messages);
        var error = await Assert.ThrowsAsync<HubException>(() => filter.OnConnectedAsync(
            new HubLifetimeContext(context.Object, services, new UserEventsHub()), _ => throw new Xunit.Sdk.XunitException("Hub must not run")));
        Assert.IsNotType<ExpectedSessionInvalidException>(error);
        Assert.Equal(Messages.GetMessage(ErrorCode.RealtimeTemporarilyUnavailable), error.Message);
        Assert.IsType<RealtimeSessionValidationException>(error.InnerException);
        Assert.DoesNotContain(Secret, error.ToString());
        Assert.True(closed.IsCancellationRequested);
        Assert.False(await registry.ValidateAsync("socket-a", CancellationToken.None));
        using var captured = await CapturedAsync(error);
        Assert.Equal("error", captured.RootElement.GetProperty("level").GetString());
        Assert.Contains(Failure(kind).GetType().Name, captured.RootElement.GetRawText());
    }

    [Fact]
    public async Task RealQueryDeadlineRemainsVisibleAndClosesAdmission()
    {
        var validator = Validator(true);
        validator.Setup(value => value.IsActiveAsync(10, 7, "device-a", It.IsAny<CancellationToken>()))
            .Returns(async (int user, int version, string session, CancellationToken token) =>
            { await Task.Delay(Timeout.Infinite, token); return true; });
        await using var services = Services(validator.Object);
        using var closed = new CancellationTokenSource();
        var error = await Assert.ThrowsAsync<RealtimeSessionValidationException>(() =>
            services.GetRequiredService<RealtimeSessionRegistry>().RegisterAsync(Context(closed).Object));
        Assert.True(closed.IsCancellationRequested);
        using var captured = await CapturedAsync(error);
        Assert.Equal("error", captured.RootElement.GetProperty("level").GetString());
        Assert.Contains(nameof(TaskCanceledException), captured.RootElement.GetRawText());
    }

    [Fact]
    public async Task ClientCancellationIsNotMisclassifiedAsInfrastructureFailure()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var validator = Validator(true);
        validator.Setup(value => value.IsActiveAsync(10, 7, "device-a", It.IsAny<CancellationToken>()))
            .Returns(async (int user, int version, string session, CancellationToken token) =>
            { entered.TrySetResult(); await Task.Delay(Timeout.Infinite, token); return true; });
        var logger = new RecordingLogger();
        await using var services = Services(validator.Object, logger);
        using var closed = new CancellationTokenSource();
        var task = services.GetRequiredService<RealtimeSessionRegistry>().RegisterAsync(Context(closed).Object);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        closed.Cancel();
        Assert.False(await task);
        Assert.Empty(logger.Errors);
    }

    [Fact]
    public async Task MethodValidationOutageCannotEnterHandlerOrBecomeExpectedWarning()
    {
        var validator = Validator(true);
        await using var services = Services(validator.Object);
        using var closed = new CancellationTokenSource();
        var context = Context(closed);
        var registry = services.GetRequiredService<RealtimeSessionRegistry>();
        Assert.True(await registry.RegisterAsync(context.Object));
        validator.Setup(value => value.IsActiveAsync(10, 7, "device-a", It.IsAny<CancellationToken>())).ThrowsAsync(Failure("timeout"));
        var filter = new RealtimeSessionFilter(registry, Messages);
        var invocation = new HubInvocationContext(context.Object, services, new UserEventsHub(),
            typeof(object).GetMethod(nameof(ToString), Type.EmptyTypes)!, Array.Empty<object>());
        var error = await Assert.ThrowsAsync<HubException>(() => filter.InvokeMethodAsync(invocation,
            _ => throw new Xunit.Sdk.XunitException("Handler must not run")).AsTask());
        Assert.True(closed.IsCancellationRequested);
        Assert.Equal(Messages.GetMessage(ErrorCode.RealtimeTemporarilyUnavailable), error.Message);
        Assert.IsType<RealtimeSessionValidationException>(error.InnerException);
    }

    [Theory]
    [InlineData("db")]
    [InlineData("redis")]
    [InlineData("timeout")]
    public async Task BackgroundValidationLogsSafeErrorButDoesNotCrashWorker(string kind)
    {
        var validator = Validator(true);
        var logger = new RecordingLogger();
        await using var services = Services(validator.Object, logger);
        using var closed = new CancellationTokenSource();
        var registry = services.GetRequiredService<RealtimeSessionRegistry>();
        Assert.True(await registry.RegisterAsync(Context(closed).Object));
        validator.Setup(value => value.IsActiveAsync(10, 7, "device-a", It.IsAny<CancellationToken>())).ThrowsAsync(Failure(kind));
        await registry.RevalidateAsync(10);
        var error = Assert.IsType<SafeDiagnosticException>(Assert.Single(logger.Errors));
        Assert.Equal(Failure(kind).GetType().Name, error.Message);
        Assert.DoesNotContain(Secret, error.ToString());
        Assert.True(closed.IsCancellationRequested);
        using var captured = await CapturedAsync(error);
        Assert.Equal("error", captured.RootElement.GetProperty("level").GetString());
    }

    [Theory]
    [InlineData("redis")]
    [InlineData("timeout")]
    public async Task RealAdmissionStoreFailureKeepsSafeCauseAndCannotBecomeSessionWarning(string kind)
    {
        var store = new Mock<IRealtimeConnectionLeaseStore>();
        store.Setup(value => value.TryAcquireAsync(10, It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(Failure(kind));
        var filter = new RealtimeConnectionLimitFilter(store.Object, Options.Create(new RealtimeConnectionOptions()),
            TimeProvider.System, Messages, NullLogger<RealtimeConnectionLimitFilter>.Instance);
        using var closed = new CancellationTokenSource();
        var error = await Assert.ThrowsAsync<HubException>(() => filter.OnConnectedAsync(
            new HubLifetimeContext(Context(closed).Object, Mock.Of<IServiceProvider>(), new UserEventsHub()),
            _ => throw new Xunit.Sdk.XunitException("Hub must not run")));
        Assert.IsType<SafeDiagnosticException>(error.InnerException);
        Assert.DoesNotContain(Secret, error.ToString());
        using var captured = await CapturedAsync(error);
        Assert.Equal("error", captured.RootElement.GetProperty("level").GetString());
        Assert.Contains(Failure(kind).GetType().Name, captured.RootElement.GetRawText());
    }

    /// <summary>Hec bir real DSN ve transport olmadan SDK-nin processor/beforeSend/envelope axinini yaddasda isledir.</summary>
    private static async Task<JsonDocument> CapturedAsync(Exception error, SentryLevel level = SentryLevel.Error)
    {
        var transport = new MemoryTransport();
        var options = new Sentry.AspNetCore.SentryAspNetCoreOptions
        { Dsn = "https://" + new string('a', 32) + "@example.test/1", Transport = transport };
        SentryPrivacy.Apply(options);
        using var client = new SentryClient(options);
        client.CaptureEvent(new SentryEvent(error) { Level = level });
        await client.FlushAsync(TimeSpan.FromSeconds(5));
        var envelope = Assert.Single(transport.Payloads);
        Assert.DoesNotContain(Secret, envelope);
        return JsonDocument.Parse(envelope.Split('\n')[2]);
    }

    /// <summary>Istehsal reyestrini yaddas validatoru ile yaradir; timer, SQL ve Redis acilmir.</summary>
    private static ServiceProvider Services(IRealtimeSessionValidator validator, RecordingLogger? logger = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["SignalR:SessionValidation:QueryTimeoutSeconds"] = "1" }).Build();
        var services = new ServiceCollection().AddLogging().AddSingleton(validator).AddRealtimeSessionSecurity(config);
        if (logger != null) services.AddSingleton<ILogger<RealtimeSessionRegistry>>(logger);
        return services.BuildServiceProvider();
    }

    /// <summary>Yalniz test kimliyi qaytarir; credential veya real sessiya istifade olunmur.</summary>
    private static Mock<HubCallerContext> Context(CancellationTokenSource closed)
    {
        var context = new Mock<HubCallerContext>();
        context.SetupGet(value => value.ConnectionId).Returns("socket-a");
        context.SetupGet(value => value.UserIdentifier).Returns("10");
        context.SetupGet(value => value.Items).Returns(new Dictionary<object, object?>());
        context.SetupGet(value => value.ConnectionAborted).Returns(closed.Token);
        context.SetupGet(value => value.User).Returns(new ClaimsPrincipal(new ClaimsIdentity([
            new Claim("userId", "10"), new Claim("sessionVersion", "7"), new Claim("sessionId", "device-a"),
            new Claim("exp", DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds().ToString())], "test")));
        context.Setup(value => value.Abort()).Callback(closed.Cancel);
        return context;
    }

    /// <summary>Etibarli ve qeyri-aktiv sessiya ssenarileri ucun eyni validator muqavilesini saxlayir.</summary>
    private static Mock<IRealtimeSessionValidator> Validator(bool active)
    {
        var validator = new Mock<IRealtimeSessionValidator>();
        validator.Setup(value => value.IsActiveAsync(10, 7, "device-a", It.IsAny<CancellationToken>())).ReturnsAsync(active);
        return validator;
    }

    /// <summary>Sirri xeta metnine qesden qoyur ki hec bir diagnostic/envelope-a sizmadigi yoxlansin.</summary>
    private static Exception Failure(string kind) => kind switch
    {
        "db" => new Npgsql.NpgsqlException(Secret),
        "redis" => new RedisConnectionException(ConnectionFailureType.UnableToConnect, Secret),
        _ => new TimeoutException(Secret)
    };

    private sealed class RecordingLogger : ILogger<RealtimeSessionRegistry>
    {
        public ConcurrentQueue<Exception?> Errors { get; } = new();

        /// <summary>Test logger-i hec bir scope melumatini saxlamir.</summary>
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        /// <summary>Test xetalarinin production log threshold-u ile gizlenmemesini temin edir.</summary>
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <summary>Yalniz Error obyektlerini thread-safe yaddas novbesine yigir; text formatter-i isledilmir.</summary>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        { if (logLevel >= LogLevel.Error) Errors.Enqueue(exception); }
    }

    private sealed class MemoryTransport : ITransport
    {
        public ConcurrentQueue<string> Payloads { get; } = new();

        /// <summary>SDK paketini yalniz yaddasda saxlayir; hec bir HTTP sorgusu getmir.</summary>
        public async Task SendEnvelopeAsync(Envelope envelope, CancellationToken cancellationToken)
        {
            using var memory = new MemoryStream();
            await envelope.SerializeAsync(memory, null, cancellationToken);
            Payloads.Enqueue(Encoding.UTF8.GetString(memory.ToArray()));
        }
    }
}
