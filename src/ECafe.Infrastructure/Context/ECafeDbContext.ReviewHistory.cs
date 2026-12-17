using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Context;

public partial class ECafeDbContext
{
    /// <summary>Receipt və şikayəti dəyişməz saxlayır; silmə ilə visit moderasiya və reaksiya/cavab versiyasını sıfırlamaq mümkün deyil.</summary>
    private void EnsureRestaurantReviewHistory()
    {
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.Entity is ReviewOperation or ReviewReport && entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("Review operation and report history is immutable.");
            if (entry.Entity is ReviewVisitState or ReviewReaction or ReviewReply && entry.State == EntityState.Deleted)
                throw new InvalidOperationException("Review state versions cannot be deleted.");
            if (entry.Entity is ReviewVisitState state && entry.State == EntityState.Modified &&
                entry.Property(nameof(ReviewVisitState.Version)).OriginalValue is int original && state.Version <= original)
                throw new InvalidOperationException("Review visit version must advance.");
            if (entry.Entity is Review && entry.State == EntityState.Modified &&
                new[] { nameof(Review.UserId), nameof(Review.RestaurantId), nameof(Review.TableSessionId) }.Any(name => entry.Property(name).IsModified))
                throw new InvalidOperationException("Review identity cannot be reassigned.");
        }
    }
}
