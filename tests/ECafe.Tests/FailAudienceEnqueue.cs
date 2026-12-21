using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ECafe.Tests;

internal sealed class FailAudienceEnqueue : SaveChangesInterceptor
{
    /// <summary>Yalniz kanal elavesi zamani lokal yazini dayandiraraq tam support rollback-ini yoxlayir.</summary>
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
        => data.Context!.ChangeTracker.Entries<AudienceEmailDelivery>().Any(row => row.State == EntityState.Added)
            ? throw new DbUpdateException("Synthetic audience enqueue failure.") : ValueTask.FromResult(result);
}
