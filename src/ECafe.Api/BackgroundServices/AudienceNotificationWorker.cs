using ECafe.Infrastructure.Services;

namespace ECafe.Api.BackgroundServices;

public sealed class AudienceNotificationWorker(IServiceScopeFactory scopes, ILogger<AudienceNotificationWorker> logger) : BackgroundService
{
    /// <summary>Fanout ve email ucun musteqil novbe saxlayir; SMTP kataloq ve support yazisini saxlamir.</summary>
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => Task.WhenAll(RunAsync(false, stoppingToken), RunAsync(true, stoppingToken));

    /// <summary>Bes saniyelik bounded batch isledir; her iterasiya oz scoped DbContext-inden istifade edir.</summary>
    private async Task RunAsync(bool sendEmail, CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    if (sendEmail) await scope.ServiceProvider.GetRequiredService<AudienceEmailProcessor>().SendAsync(10, token);
                    else await scope.ServiceProvider.GetRequiredService<RestaurantDiscoveryProcessor>().ExpandAsync(100, token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception) { logger.LogError("Audience notification processing failed; pending work retained."); }
                await timer.WaitForNextTickAsync(token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }
}
