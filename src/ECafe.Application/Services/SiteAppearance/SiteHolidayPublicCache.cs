using System.Data.Common;
using ECafe.Application.DTOs.SiteAppearance;

namespace ECafe.Application.Services.SiteAppearance;

public sealed class SiteHolidayPublicCache(TimeProvider clock)
{
    public static readonly TimeSpan FreshLifetime = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan StaleLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan FailureRetry = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);
    private readonly object sync = new();
    private readonly SemaphoreSlim refresh = new(1, 1);
    private SiteHolidayValue? value;
    private DateTimeOffset verifiedAt;
    private DateTimeOffset nextReadAt;
    private bool failed;
    private long generation;

    public async Task<SiteHolidayPublicResponse> GetAsync(Func<CancellationToken, Task<SiteHolidayValue>> loader, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (sync) { if (clock.GetUtcNow() < nextReadAt) return Response(); }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(ReadTimeout);
        var acquired = false;
        long started = -1;
        try
        {
            await refresh.WaitAsync(timeout.Token);
            acquired = true;
            lock (sync)
            {
                if (clock.GetUtcNow() < nextReadAt) return Response();
                started = generation;
            }
            var current = await loader(timeout.Token).WaitAsync(timeout.Token);
            StoreValidated(current);
        }
        catch (Exception error) when (!token.IsCancellationRequested && IsReadFailure(error))
        {
            lock (sync)
            {
                if (started == generation)
                {
                    failed = true;
                    nextReadAt = clock.GetUtcNow().Add(FailureRetry);
                }
            }
        }
        finally { if (acquired) refresh.Release(); }
        token.ThrowIfCancellationRequested();
        lock (sync) return Response();
    }

    /// <summary>Yalnız commit-dən sonra və ya uğurlu DB oxumasından gələn dəyəri qəbul edir; gecikmiş köhnə oxuma yeni admin yazısını əvəz etmir.</summary>
    public void StoreValidated(SiteHolidayValue current)
    {
        lock (sync)
        {
            if (value is not null && current.Revision < value.Revision) return;
            value = current;
            verifiedAt = clock.GetUtcNow();
            nextReadAt = verifiedAt.Add(FreshLifetime);
            failed = false;
            generation++;
        }
    }

    /// <summary>Yalnız DB, şəbəkə vaxtı və pozulmuş ayar xətalarında dekoru fail-soft edir; digər proqramlaşdırma xətalarını gizlətmir.</summary>
    private static bool IsReadFailure(Exception error)
        => error is DbException or TimeoutException or OperationCanceledException or InvalidDataException ||
            error is InvalidOperationException { InnerException: DbException or TimeoutException };

    /// <summary>Qısa fasilədə son yoxlanmış ayarı stale kimi verir; beş dəqiqədən köhnə və naməlum ayarda təhlükəsiz standart görünüş saxlanır.</summary>
    private SiteHolidayPublicResponse Response()
        => value is not null && clock.GetUtcNow() - verifiedAt <= StaleLifetime
            ? new(value.Enabled, value.Enabled ? value.PresetKey : null, value.Revision,
                failed || clock.GetUtcNow() - verifiedAt > FreshLifetime ? "stale" : "current")
            : new(false, null, null, "unavailable");
}
