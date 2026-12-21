using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Context;

public partial class ECafeDbContext
{
    public DbSet<TablePanorama> TablePanoramas { get; set; } = null!;
    public DbSet<TablePanoramaOperation> TablePanoramaOperations { get; set; } = null!;

    /// <summary>UUID cavab tarixçəsini sonrakı redaktə və silinmədən qoruyur.</summary>
    private void EnsureTablePanoramaHistory()
    {
        if (ChangeTracker.Entries<TablePanoramaOperation>().Any(row =>
            row.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Table panorama operation history is immutable.");
    }
}
