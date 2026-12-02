using System.Collections.Concurrent;
using ECafe.Application.Services.Auth.Abstract;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using ECafe.Shared.Diagnostics;

namespace ECafe.Api.Realtime.Sessions;

public sealed class RealtimeSessionRegistry(IServiceScopeFactory scopes, IOptions<RealtimeSessionOptions> options,
    TimeProvider clock, ILogger<RealtimeSessionRegistry> logger) : BackgroundService, IUserSessionInvalidationObserver
{
    private readonly ConcurrentDictionary<string, Connection> _connections = new(StringComparer.Ordinal);

    /// <summary>Bağlantını yoxlamadan əvvəl qeyd edir ki, admission ilə eyni vaxtda gələn logout siqnalı itməsin.</summary>
    /// <exception cref="RealtimeSessionValidationException">Baza/timeout ugursuzlugu normal sessiya reddinden ayri qaytarilir.</exception>
    public async Task<bool> RegisterAsync(HubCallerContext context)
    {
        var identity = RealtimeSessionIdentity.Read(context.User);
        if (identity == null || identity.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture) != context.UserIdentifier)
            return false;
        var connection = new Connection(identity, context.Abort, context.ConnectionAborted);
        if (!_connections.TryAdd(context.ConnectionId, connection)) return false;
        try
        {
            if (await CheckAsync(connection, context.ConnectionAborted, throwOnUnavailable: true)) return true;
        }
        catch { Remove(context.ConnectionId); throw; }
        Remove(context.ConnectionId);
        return false;
    }

    /// <summary>Disconnect və admission xətasında yalnız həmin məntiqi bağlantının qeydini buraxır.</summary>
    public void Remove(string connectionId) => _connections.TryRemove(connectionId, out _);

    /// <summary>Gələcək hub metodlarında da ləğv olunmuş və ya vaxtı bitmiş sessiya ilə əməliyyata yol vermir.</summary>
    /// <exception cref="RealtimeSessionValidationException">Infrastruktur yoxlamasi alinmadiqda client ucun temporary-unavailable secilir.</exception>
    public Task<bool> ValidateAsync(string connectionId, CancellationToken cancellationToken)
        => _connections.TryGetValue(connectionId, out var connection)
            ? CheckAsync(connection, cancellationToken, throwOnUnavailable: true) : Task.FromResult(false);

    /// <summary>Commitdən sonrakı lokal siqnalı gözləyərək uyğun cihazları yoxlayır; başqa cihaz və yeni etibarlı token qorunur.</summary>
    public Task RevalidateAsync(int userId, string? sessionId = null)
        => CheckManyAsync(_connections.Values.Where(connection => connection.Identity.UserId == userId &&
            (sessionId == null || connection.Identity.SessionId == sessionId)), CancellationToken.None);

    /// <summary>Digər API nüsxələrinin və itmiş siqnalların ləğvlərini Redis-dən asılı olmadan cari bazadan tutur.</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.IntervalSeconds), clock);
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await CheckManyAsync(_connections.Values, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    /// <summary>Server dayanarkən bağlantıları buraxır; arxa plandakı yoxlamaları gözlənilməyən task kimi saxlamır.</summary>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        foreach (var connection in _connections.Values) connection.Abort();
        await base.StopAsync(cancellationToken);
    }

    /// <summary>Toplu yoxlamanın bazaya paralel yükünü dörd sorğu ilə məhdudlaşdırır.</summary>
    private Task CheckManyAsync(IEnumerable<Connection> connections, CancellationToken cancellationToken)
        => Parallel.ForEachAsync(connections, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken },
            async (connection, token) => { await CheckAsync(connection, token); });

    /// <summary>Fail-closed baglayir; admission/metod ucun infrastrukturu ayri xeta edir, arxa planda sirrsiz Error loglayir.</summary>
    private async Task<bool> CheckAsync(Connection connection, CancellationToken cancellationToken, bool throwOnUnavailable = false)
    {
        if (connection.IsAborted || connection.Closed.IsCancellationRequested) return false;
        if (connection.Identity.ExpiresAt <= clock.GetUtcNow()) { connection.Abort(); return false; }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, connection.Closed);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.QueryTimeoutSeconds));
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var identity = connection.Identity;
            var valid = await scope.ServiceProvider.GetRequiredService<IRealtimeSessionValidator>()
                .IsActiveAsync(identity.UserId, identity.SessionVersion, identity.SessionId, timeout.Token);
            if (!valid || identity.ExpiresAt <= clock.GetUtcNow() || connection.IsAborted)
            {
                connection.Abort();
                return false;
            }
            return !connection.Closed.IsCancellationRequested;
        }
        catch (OperationCanceledException) when (connection.Closed.IsCancellationRequested || cancellationToken.IsCancellationRequested) { return false; }
        catch (Exception error)
        {
            connection.Abort();
            if (throwOnUnavailable) throw new RealtimeSessionValidationException(error);
            logger.LogError(SafeDiagnosticException.ForLogging(error),
                "Realtime session validation unavailable ({ErrorType}); closing connection.", error.GetType().Name);
            return false;
        }
    }

    private sealed class Connection(RealtimeSessionIdentity identity, Action abort, CancellationToken closed)
    {
        private int _aborted;
        public RealtimeSessionIdentity Identity { get; } = identity;
        public CancellationToken Closed { get; } = closed;
        public bool IsAborted => Volatile.Read(ref _aborted) != 0;

        /// <summary>Paralel logout və periodik yoxlamada eyni bağlantını yalnız bir dəfə serverdən bağlayır.</summary>
        public void Abort()
        {
            if (Interlocked.Exchange(ref _aborted, 1) == 0) abort();
        }
    }
}
