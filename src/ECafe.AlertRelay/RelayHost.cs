using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.Sqlite;

namespace ECafe.AlertRelay;

public static class RelayHost
{
    public static async Task Main(string[] args)
    {
        try { await Build(args).RunAsync(); }
        catch (Exception) { Console.Error.WriteLine("Alert relay stopped; private details withheld."); Environment.ExitCode = 1; }
    }

    /// <summary>API/Redis/PostgreSQL-den asil olmayan servisdir; sirrler yalniz qorunan JSON faylindan yuklenir.</summary>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateSlimBuilder(args);
        builder.Configuration.Sources.Clear();
        var path = Environment.GetEnvironmentVariable("ECAFE_ALERT_CONFIG");
        if (!string.IsNullOrEmpty(path))
        {
            var info = new FileInfo(path);
            if (!Path.IsPathFullyQualified(path) || info.Length > 16384 || info.LinkTarget is not null
                || (!OperatingSystem.IsWindows() && File.GetUnixFileMode(path) != (UnixFileMode.UserRead | UnixFileMode.UserWrite)))
                throw new InvalidOperationException("Protected alert configuration required.");
            builder.Configuration.AddJsonFile(path, optional: false, reloadOnChange: false);
        }
        builder.Logging.ClearProviders(); builder.Logging.AddJsonConsole(); builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.ConfigureKestrel(server => server.Limits.MaxRequestBodySize = RelaySettings.BodyLimit);
        builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
        builder.Services.AddSingleton(_ => new HttpClient(new SocketsHttpHandler
            { AllowAutoRedirect = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(5) })
            { Timeout = TimeSpan.FromSeconds(10) });
        // HttpClientFactory logger-i qeyd edilmir: Telegram tokeni request yolunda yerlesir.
        builder.Services.AddSingleton<AlertOutbox>(); builder.Services.AddSingleton<TelegramSender>();
        builder.Services.AddSingleton<DeliveryWorker>();
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = 429;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(_ =>
                RateLimitPartition.GetFixedWindowLimiter("relay", _ => new FixedWindowRateLimiterOptions
                    { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            options.AddConcurrencyLimiter("webhook", limiter =>
                { limiter.PermitLimit = 8; limiter.QueueLimit = 0; limiter.QueueProcessingOrder = QueueProcessingOrder.OldestFirst; });
        });
        configure?.Invoke(builder);
        var settings = builder.Configuration.Get<RelaySettings>() ?? new(); settings.Validate();
        builder.WebHost.UseUrls(settings.ListenUrl);
        builder.Services.AddSingleton(settings);
        if (settings.EnableDelivery) builder.Services.AddHostedService(provider => provider.GetRequiredService<DeliveryWorker>());
        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            try { await next(); }
            catch (Exception)
            {
                if (!context.Response.HasStarted) { context.Response.Clear(); context.Response.StatusCode = 503; }
            }
        });
        app.UseRateLimiter();
        app.MapPost("/hooks/sentry", ReceiveAsync).RequireRateLimiting("webhook");
        app.MapGet("/health/ready", (AlertOutbox outbox, TimeProvider clock) =>
            outbox.IsHealthy(clock.GetUtcNow()) ? Results.Ok(new { status = "ready" }) : Results.StatusCode(503));
        return app;
    }

    /// <summary>HMAC evvel yoxlanir, yalniz minimal hadiseye durable 202 verilir; network gonderisi burada yoxdur.</summary>
    private static async Task<IResult> ReceiveAsync(HttpRequest request, RelaySettings settings, AlertOutbox outbox,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!request.HasJsonContentType() || request.Headers.ContentEncoding.Count > 0) return Results.StatusCode(415);
        if (request.ContentLength > RelaySettings.BodyLimit) return Results.StatusCode(413);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        while (true)
        {
            var count = await request.Body.ReadAsync(chunk, timeout.Token);
            if (count == 0) break;
            if (buffer.Length + count > RelaySettings.BodyLimit) return Results.StatusCode(413);
            buffer.Write(chunk, 0, count);
        }
        var body = buffer.ToArray();
        if (!SentryWebhook.Verify(body, request.Headers["Sentry-Hook-Signature"].ToString(), settings.SigningSecret))
            return Results.Unauthorized();
        // Diger imzali integration hadiseleri tetbiq edilmir, lakin provider-e yeniden cehd etdirilmir.
        if (request.Headers["Sentry-Hook-Resource"] != "event_alert") return Results.Accepted();
        try
        {
            var entry = SentryWebhook.Parse(body, settings, clock.GetUtcNow());
            if (entry is null) return Results.Accepted();
            return outbox.Enqueue(entry, clock.GetUtcNow()) == EnqueueResult.Full
                ? Results.StatusCode(503) : Results.Accepted();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentOutOfRangeException)
        { return Results.BadRequest(); }
        catch (SqliteException) { return Results.StatusCode(503); }
    }
}
