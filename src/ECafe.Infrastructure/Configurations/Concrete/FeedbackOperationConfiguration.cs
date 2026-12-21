using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class FeedbackOperationConfiguration : IEntityTypeConfiguration<FeedbackOperation>
{
    public void Configure(EntityTypeBuilder<FeedbackOperation> builder)
    {
        builder.ToTable("operations", "feedback");
        builder.HasKey(row => new { row.UserId, row.RequestId });
        builder.Property(row => row.Scope).HasMaxLength(16);
        builder.Property(row => row.Kind).HasMaxLength(16);
        builder.Property(row => row.Fingerprint).HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FeedbackThread>().WithMany().HasForeignKey(row => row.ThreadId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FeedbackEntry>().WithMany().HasForeignKey(row => row.EntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Restaurant>().WithMany().HasForeignKey(row => row.ScopeRestaurantId).OnDelete(DeleteBehavior.Restrict);
    }
}
