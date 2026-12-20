using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class FeedbackReadConfiguration : IEntityTypeConfiguration<FeedbackRead>
{
    public void Configure(EntityTypeBuilder<FeedbackRead> builder)
    {
        builder.ToTable("reads", "feedback");
        builder.HasKey(row => new { row.ThreadId, row.UserId, row.Audience });
        builder.Property(row => row.Audience).HasMaxLength(16);
        builder.HasOne(row => row.Thread).WithMany(row => row.Reads).HasForeignKey(row => row.ThreadId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
