using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ECafe.Tests;

internal sealed class RealtimeClaimRollbackInterceptor : SaveChangesInterceptor
{
    /// <summary>Lease DB-yə yazıldıqdan sonra sintetik nasazlıq yaradır ki, transaction rollback-i real PostgreSQL-də yoxlanılsın.</summary>
    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context!.ChangeTracker.Entries<OutboxEvent>().Any(row => row.Entity.LockedUntil != null))
            throw new InvalidOperationException("Synthetic claim failure after persistence");
        return ValueTask.FromResult(result);
    }
}
