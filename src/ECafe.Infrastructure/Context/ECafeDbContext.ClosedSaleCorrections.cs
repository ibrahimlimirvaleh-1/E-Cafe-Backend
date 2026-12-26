using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Context;

public partial class ECafeDbContext
{
    /// <summary>Hər SaveChanges variantında əvvəl saxlanmış satış düzəlişinin dəyişdirilməsini və silinməsini rədd edir.</summary>
    private void EnsureClosedSaleCorrectionHistory()
    {
        if (ChangeTracker.Entries<ClosedSaleCorrection>().Any(row => row.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Closed sale corrections are immutable.");
    }
}
