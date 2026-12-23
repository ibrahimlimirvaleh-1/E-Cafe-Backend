using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Context;

public partial class ECafeDbContext
{
    public DbSet<ManualSettlementOperation> ManualSettlementOperations { get; set; } = null!;

    /// <summary>Qeydə alınmış fiziki ödənişi və UUID nəticəsini sonradan dəyişmə/silmədən qoruyur.</summary>
    private void EnsureManualSettlementHistory()
    {
        if (ChangeTracker.Entries<ManualSettlementOperation>().Any(row => row.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<Payment>().Any(row => row.State is EntityState.Modified or EntityState.Deleted &&
                (row.Entity.IsManual || row.OriginalValues.GetValue<bool>(nameof(Payment.IsManual)))))
            throw new InvalidOperationException("Recorded manual payment history is immutable.");
    }
}
