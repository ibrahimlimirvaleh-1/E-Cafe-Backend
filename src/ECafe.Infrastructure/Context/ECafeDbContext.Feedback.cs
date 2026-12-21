using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Context;

public partial class ECafeDbContext
{
    public DbSet<FeedbackThread> FeedbackThreads { get; set; } = null!;
    public DbSet<FeedbackEntry> FeedbackEntries { get; set; } = null!;
    public DbSet<FeedbackRead> FeedbackReads { get; set; } = null!;
    public DbSet<FeedbackOperation> FeedbackOperations { get; set; } = null!;

    /// <summary>Bütün SaveChanges overload-larında göndərilmiş mesaj və əməliyyat receipt-ini dəyişməz saxlayır.</summary>
    private void EnsureFeedbackHistory()
    {
        if (ChangeTracker.Entries().Any(entry => entry.Entity is FeedbackEntry or FeedbackOperation &&
            entry.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Feedback history is immutable.");
    }
}
