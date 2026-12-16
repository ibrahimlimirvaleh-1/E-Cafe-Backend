using ECafe.Infrastructure.Services.Campaigns;

namespace ECafe.Api.BackgroundServices;

public sealed class CampaignBroadcastWorker(IServiceScopeFactory scopeFactory, ILogger<CampaignBroadcastWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        => await Task.WhenAll(RunAsync(false, stoppingToken), RunAsync(true, stoppingToken));

    /// <summary>Fanout və email üçün ayrı scope/timer saxlayır; yavaş SMTP sayt və mobil bildirişlərin yaradılmasını saxlamır.</summary>
    private async Task RunAsync(bool sendEmail, CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await ProcessAsync(sendEmail, stoppingToken);
                await timer.WaitForNextTickAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    /// <summary>Seçilmiş kanalı ayrıca DB context ilə məhdud batch-də emal edir; təhlükəsizlik email növbəsini tutmur.</summary>
    private async Task ProcessAsync(bool sendEmail, CancellationToken token)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var processor = scope.ServiceProvider.GetRequiredService<CampaignBroadcastProcessor>();
            if (sendEmail) await processor.SendEmailsAsync(10, token);
            else await processor.ExpandAsync(100, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            logger.LogError("Campaign broadcast processing failed; pending work will be retried.");
        }
    }
}
