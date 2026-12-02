namespace ECafe.AlertRelay;

public sealed class DeliveryWorker(AlertOutbox outbox, TelegramSender sender, TimeProvider clock,
    ILogger<DeliveryWorker> logger) : BackgroundService
{
    /// <summary>Qebul eden HTTP sorgusu Telegram-i gozlemir; pending hadiseler ayri worker ile gonderilir.</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try { await ProcessOneAsync(stoppingToken); }
                catch (Exception) when (!stoppingToken.IsCancellationRequested)
                { logger.LogWarning("Alert queue processing failed; details withheld."); }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    /// <summary>Lease ve netice ayri durable transaction-lardir; service crash-da at-least-once semantikasi qalir.</summary>
    public async Task<bool> ProcessOneAsync(CancellationToken cancellationToken)
    {
        var item = outbox.Claim(clock.GetUtcNow());
        if (item is null) return false;
        var result = await sender.SendAsync(item, cancellationToken);
        outbox.Complete(item, result, clock.GetUtcNow());
        if (result.Disposition != SendDisposition.Accepted)
            logger.LogWarning("Alert delivery not confirmed. Disposition: {Disposition}", result.Disposition);
        return true;
    }
}
