using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ECafe.AlertRelay;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace ECafe.Tests;

public sealed class AlertRelayTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ecafe-alert-tests-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private const string Secret = "synthetic-signing-secret-not-for-production";

    /// <summary>Sintetik testler private token ve live server/B2 istifade etmir.</summary>
    private RelaySettings Settings() => new()
    {
        SigningSecret = Secret, TelegramToken = "123456789:" + new string('A', 35), ChatId = 12345,
        ProjectId = "42", Organization = "ecafe-test", DataDirectory = _folder, EnableDelivery = false
    };

    /// <summary>Body-e qesden sirr/sexsi melumat qoyulur ki queue ve Telegram-dan cixarildigi yoxlanilsin.</summary>
    private static byte[] Payload(string level = "error", string environment = "Production", string project = "42",
        string? eventId = null, DateTimeOffset? time = null)
        => JsonSerializer.SerializeToUtf8Bytes(new { action = "triggered", data = new { @event = new {
            project, issue_id = "123", event_id = eventId ?? new string('a', 32), level, environment,
            timestamp = (time ?? Now).ToUnixTimeSeconds(), message = "synthetic-private-password",
            user = new { email = "private@example.com" }, request = new { url = "https://evil.example/?token=private" } } } });

    [Fact]
    public void SignatureUsesExactBodyAndRejectsForgery()
    {
        var body = Payload();
        var signature = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), body));
        Assert.True(SentryWebhook.Verify(body, signature, Secret));
        Assert.False(SentryWebhook.Verify(body.Concat(new byte[] { 32 }).ToArray(), signature, Secret));
        Assert.False(SentryWebhook.Verify(body, new string('0', 64), Secret));
        Assert.False(SentryWebhook.Verify(body, "not-hex", Secret));
    }

    [Theory]
    [InlineData("warning", "Production", "42")]
    [InlineData("info", "Production", "42")]
    [InlineData("error", "Development", "42")]
    [InlineData("error", "Production", "43")]
    public void NonCriticalOrWrongProjectEventsAreIgnored(string level, string environment, string project)
        => Assert.Null(SentryWebhook.Parse(Payload(level, environment, project), Settings(), Now));

    [Fact]
    public void SignedOldAndFutureEventsCannotReplayAfterDedupeExpiry()
    {
        Assert.Null(SentryWebhook.Parse(Payload(time: Now.AddMinutes(-16)), Settings(), Now));
        Assert.Null(SentryWebhook.Parse(Payload(time: Now.AddMinutes(3)), Settings(), Now));
        Assert.NotNull(SentryWebhook.Parse(Payload("fatal"), Settings(), Now));
    }

    [Fact]
    public void OutboxSurvivesRestartDeduplicatesAndGroupsRepeats()
    {
        var store = new AlertOutbox(Settings());
        var entry = new AlertEvent("42", "123", new string('a', 32), "error");
        Assert.Equal(EnqueueResult.Accepted, store.Enqueue(entry, Now));
        Assert.Equal(EnqueueResult.Duplicate, store.Enqueue(entry, Now));
        store.Enqueue(entry with { EventId = new string('b', 32) }, Now);
        var reopened = new AlertOutbox(Settings());
        var delivery = Assert.IsType<Delivery>(reopened.Claim(Now));
        Assert.Equal(2, delivery.Count);
        Assert.Null(store.Claim(Now.AddSeconds(6)));
        reopened.Complete(delivery, new(SendDisposition.Accepted), Now);
        store.Enqueue(entry with { EventId = new string('c', 32) }, Now.AddSeconds(10));
        Assert.Null(store.Claim(Now.AddMinutes(14)));
        Assert.Equal(1, Assert.IsType<Delivery>(store.Claim(Now.AddMinutes(15))).Count);
        var raw = Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(_folder, "alerts.db")));
        Assert.DoesNotContain("synthetic-private-password", raw);
        Assert.DoesNotContain("private@example.com", raw);
    }

    [Fact]
    public void ConcurrentEventsAndInFlightArrivalAreNotLost()
    {
        var store = new AlertOutbox(Settings());
        Parallel.For(0, 12, i => store.Enqueue(new("42", "123", i.ToString("x32"), "error"), Now));
        var first = Assert.IsType<Delivery>(store.Claim(Now));
        Assert.Equal(12, first.Count);
        store.Enqueue(new("42", "123", new string('d', 32), "error"), Now.AddSeconds(1));
        store.Complete(first, new(SendDisposition.Accepted), Now);
        Assert.Equal(1, Assert.IsType<Delivery>(store.Claim(Now.AddMinutes(15))).Count);
    }

    [Fact]
    public void CrashLeaseExpiryAndTelegram429AreBounded()
    {
        var store = new AlertOutbox(Settings());
        store.Enqueue(new("42", "123", new string('a', 32), "fatal"), Now);
        var first = Assert.IsType<Delivery>(store.Claim(Now));
        var second = Assert.IsType<Delivery>(store.Claim(Now.AddSeconds(121)));
        store.Complete(first, new(SendDisposition.Accepted), Now.AddSeconds(122));
        store.Complete(second, new(SendDisposition.Retry, 120), Now.AddSeconds(123));
        Assert.Null(store.Claim(Now.AddSeconds(242)));
        Assert.NotNull(store.Claim(Now.AddSeconds(244)));
    }

    [Fact]
    public void FatalEscalationBypassesOnlyIssueCooldownAndDeadLetterMakesHealthFail()
    {
        var store = new AlertOutbox(Settings());
        store.Enqueue(new("42", "123", new string('a', 32), "error"), Now);
        store.Complete(store.Claim(Now)!, new(SendDisposition.Accepted), Now);
        store.Enqueue(new("42", "123", new string('b', 32), "fatal"), Now.AddSeconds(7));
        var item = Assert.IsType<Delivery>(store.Claim(Now.AddSeconds(7)));
        store.Complete(item, new(SendDisposition.PermanentFailure), Now.AddSeconds(8));
        Assert.False(store.IsHealthy(Now.AddSeconds(9)));
        Assert.Null(store.Claim(Now.AddDays(1)));
    }

    [Fact]
    public void HealthDoesNotMistakeNormalCooldownForFailureOrHideOldBacklog()
    {
        var store = new AlertOutbox(Settings());
        store.Enqueue(new("42", "123", new string('a', 32), "error"), Now);
        store.Complete(store.Claim(Now)!, new(SendDisposition.Accepted), Now);
        store.Enqueue(new("42", "123", new string('b', 32), "error"), Now.AddSeconds(1));
        Assert.True(store.IsHealthy(Now.AddMinutes(14)));
        store.Enqueue(new("42", "123", new string('c', 32), "error"), Now.AddMinutes(31));
        Assert.False(store.IsHealthy(Now.AddMinutes(32)));
    }

    [Fact]
    public async Task TelegramRejectsUntrustedMessageIdentifiersBeforeNetwork()
    {
        using var handler = new RecordingHandler(200, "{}"); using var client = new HttpClient(handler);
        var result = await new TelegramSender(client, Settings()).SendAsync(new("key", "lease", "42", "123\nprivate-data", "error", 1), default);
        Assert.Equal(SendDisposition.PermanentFailure, result.Disposition);
        Assert.Null(handler.Uri);
    }

    [Theory]
    [InlineData(200, "{\"ok\":true,\"result\":{\"message_id\":1}}", SendDisposition.Accepted)]
    [InlineData(302, "{}", SendDisposition.Retry)]
    [InlineData(403, "{\"ok\":false,\"description\":\"synthetic-secret\"}", SendDisposition.PermanentFailure)]
    [InlineData(429, "{\"ok\":false,\"parameters\":{\"retry_after\":90}}", SendDisposition.Retry)]
    public async Task TelegramSendsOnlyMinimalPlainText(int status, string response, SendDisposition expected)
    {
        using var handler = new RecordingHandler(status, response);
        using var client = new HttpClient(handler);
        var result = await new TelegramSender(client, Settings()).SendAsync(new("key", "lease", "42", "123", "error", 7), default);
        Assert.Equal(expected, result.Disposition);
        if (status == 429) Assert.Equal(90, result.RetryAfterSeconds);
        Assert.Equal("api.telegram.org", handler.Uri!.Host);
        Assert.Contains("/sendMessage", handler.Uri.AbsolutePath);
        Assert.DoesNotContain("parse_mode", handler.Body);
        Assert.DoesNotContain("private@example.com", handler.Body);
        Assert.DoesNotContain("synthetic-private-password", handler.Body);
        Assert.DoesNotContain("evil.example", handler.Body);
        Assert.Contains("ecafe-test/issues/123/", handler.Body);
    }

    [Fact]
    public async Task HttpWebhookRejectsUnsignedAndOnlyDurablyQueuesSignedEvents()
    {
        var settings = Settings();
        await using var app = RelayHost.Build([], builder =>
        {
            builder.WebHost.UseTestServer();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> {
                ["SigningSecret"] = settings.SigningSecret, ["TelegramToken"] = settings.TelegramToken,
                ["ChatId"] = settings.ChatId.ToString(), ["ProjectId"] = settings.ProjectId,
                ["Organization"] = settings.Organization, ["DataDirectory"] = _folder, ["EnableDelivery"] = "false" });
        });
        await app.StartAsync(); using var client = app.GetTestClient();
        var bytes = Payload(time: DateTimeOffset.UtcNow);
        using var unsigned = new ByteArrayContent(bytes); unsigned.Headers.ContentType = new("application/json");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/hooks/sentry", unsigned)).StatusCode);
        using var signed = new HttpRequestMessage(HttpMethod.Post, "/hooks/sentry") { Content = new ByteArrayContent(bytes) };
        signed.Content.Headers.ContentType = new("application/json");
        signed.Headers.Add("Sentry-Hook-Resource", "event_alert");
        signed.Headers.Add("Sentry-Hook-Signature", Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), bytes)));
        Assert.Equal(HttpStatusCode.Accepted, (await client.SendAsync(signed)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);
        using var large = new ByteArrayContent(new byte[RelaySettings.BodyLimit + 1]);
        large.Headers.ContentType = new("application/json");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.PostAsync("/hooks/sentry", large)).StatusCode);
        using var invalidType = new StringContent("not-json");
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await client.PostAsync("/hooks/sentry", invalidType)).StatusCode);
        // Global RPS limiti test serverde yoxlanir; real provider-e hec bir sorgu yoxdur.
        HttpStatusCode last = HttpStatusCode.OK;
        for (var i = 0; i < 121; i++) last = (await client.GetAsync("/health/ready")).StatusCode;
        Assert.Equal(HttpStatusCode.TooManyRequests, last);
    }

    /// <summary>Fayllar yalniz bu testin yaratdigi unikal temp qovlugundan silinir.</summary>
    public void Dispose()
    {
        var full = Path.GetFullPath(_folder);
        var parent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(parent, StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(full).StartsWith("ecafe-alert-tests-", StringComparison.Ordinal))
            throw new InvalidOperationException("Unsafe test cleanup path.");
        if (Directory.Exists(full)) Directory.Delete(full, recursive: true);
    }

    private sealed class RecordingHandler(int status, string response) : HttpMessageHandler
    {
        public Uri? Uri { get; private set; }
        public string Body { get; private set; } = "";
        /// <summary>Transport mock-u real Telegram-a hec bir sorgu gondermir.</summary>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        { Uri = request.RequestUri; Body = await request.Content!.ReadAsStringAsync(cancellationToken); return new((HttpStatusCode)status) { Content = new StringContent(response) }; }
    }
}
