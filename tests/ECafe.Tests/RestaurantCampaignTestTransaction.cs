using ECafe.Application.Repository;
using Microsoft.EntityFrameworkCore.Storage;

namespace ECafe.Tests;

/// <summary>Kampaniya testlərinin izolyasiya edilmiş köməkçi resursunu təmin edir.</summary>
internal sealed class RestaurantCampaignTestTransaction(IDbContextTransaction? transaction) : IApplicationDbTransaction
{
    /// <summary>Yalnız fixture-in transaction yazılarını təsdiqləyir.</summary>
    public Task CommitAsync(CancellationToken cancellationToken = default) => transaction?.CommitAsync(cancellationToken) ?? Task.CompletedTask;
    /// <summary>Uğursuz fixture yazısını geri alır.</summary>
    public Task RollbackAsync(CancellationToken cancellationToken = default) => transaction?.RollbackAsync(cancellationToken) ?? Task.CompletedTask;
    /// <summary>Commit edilməyən test transaction-ını bağlayır.</summary>
    public ValueTask DisposeAsync() => transaction?.DisposeAsync() ?? ValueTask.CompletedTask;
}
