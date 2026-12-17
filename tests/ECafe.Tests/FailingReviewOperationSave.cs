using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ECafe.Tests;

internal sealed class FailingReviewOperationSave : SaveChangesInterceptor
{
    /// <summary>Biznes yazısından sonrakı receipt/audit save-ni qəsdən dayandırıb real transaction rollback-i yoxlayır.</summary>
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context!.ChangeTracker.Entries<ReviewOperation>().Any(row => row.State == EntityState.Added))
            throw new DbUpdateException("Synthetic review receipt failure.");
        return ValueTask.FromResult(result);
    }
}
