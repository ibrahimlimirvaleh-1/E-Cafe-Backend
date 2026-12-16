using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ECafe.Tests;

internal sealed class HolidayPostSaveFailure : SaveChangesInterceptor
{
    /// <summary>Transaction daxilində DB yazısından sonra xəta yaradır ki, ayar və auditin birlikdə rollback-i sübut olunsun.</summary>
    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("Synthetic holiday post-save failure");
}
