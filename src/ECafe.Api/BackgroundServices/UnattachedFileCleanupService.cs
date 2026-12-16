using ECafe.Application.Repositories.File;
using ECafe.Application.Repository;
using ECafe.Application.Services.MinIO.Abstracts;

namespace ECafe.Api.BackgroundServices
{
    public sealed class UnattachedFileCleanupService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<UnattachedFileCleanupService> _logger;
        private readonly TimeSpan _interval;
        private readonly TimeSpan _fileTtl;
        private const int BatchSize = 100;

        public UnattachedFileCleanupService(
            IServiceScopeFactory scopeFactory,
            IConfiguration configuration,
            ILogger<UnattachedFileCleanupService> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
            _interval = TimeSpan.FromMinutes(
                configuration.GetValue("FileCleanup:IntervalMinutes", 60));
            _fileTtl = TimeSpan.FromHours(
                configuration.GetValue("FileCleanup:UnattachedFileTtlHours", 24));
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await CleanupAsync(stoppingToken);

            using var timer = new PeriodicTimer(_interval);

            try
            {
                while (await timer.WaitForNextTickAsync(stoppingToken))
                {
                    await CleanupAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _logger.LogDebug("Unattached file cleanup service stopped.");
            }
        }

        /// <summary>Köhnə namizədləri seçir; hər fayl üçün ayrıca scope və kilid altında cari qoşulmanı yenidən yoxlayır.</summary>
        private async Task CleanupAsync(CancellationToken stoppingToken)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var fileRepository = scope.ServiceProvider.GetRequiredService<IFileRepository>();

                var cutoffUtc = DateTime.UtcNow.Subtract(_fileTtl);
                var files = await fileRepository.GetUnattachedOlderThanAsync(cutoffUtc, BatchSize);

                foreach (var file in files)
                {
                    stoppingToken.ThrowIfCancellationRequested();

                    try
                    {
                        using var itemScope = _scopeFactory.CreateScope();
                        await CleanupFileAsync(itemScope.ServiceProvider, file.Id, cutoffUtc, stoppingToken);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ECafe.Shared.Diagnostics.SafeDiagnosticException.ForLogging(ex), "Failed to cleanup unattached file {FileId}", file.Id);
                    }
                }

            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                _logger.LogError(ECafe.Shared.Diagnostics.SafeDiagnosticException.ForLogging(ex), "Unattached file cleanup failed.");
            }
        }

        /// <summary>Namizəd seçildikdən sonra bağlanmış şəkli silmir; fayl kilidini storage silinməsi və DB təsdiqinədək saxlayır.</summary>
        internal static async Task CleanupFileAsync(IServiceProvider services, int fileId, DateTime cutoffUtc, CancellationToken token)
        {
            var files = services.GetRequiredService<IFileRepository>();
            var transactions = services.GetRequiredService<IApplicationDbTransactionFactory>();
            await using var transaction = await transactions.BeginTransactionAsync(token);
            await files.AcquireWriteLockAsync(fileId, token);
            var file = await files.GetAttachableByIdAsync(fileId);
            if (file is null || file.CreatedAt >= cutoffUtc) return;
            await services.GetRequiredService<IMinioService>().DeleteFileAsync(file.Token);
            await files.Delete(file);
            await files.SaveChangesAsync();
            await transaction.CommitAsync(token);
        }
    }
}
