using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class ReviewReplyConfiguration : IEntityTypeConfiguration<ReviewReply>
{
    /// <summary>Restoranın bir cavabını və silmədən sonra da qalacaq konflikt versiyasını rəyə bağlayır.</summary>
    public void Configure(EntityTypeBuilder<ReviewReply> builder)
    {
        builder.ToTable("review_replies", "review");
        builder.HasKey(row => row.ReviewId);
        builder.Property(row => row.Version).IsConcurrencyToken();
        builder.HasOne(row => row.Review).WithOne(row => row.Reply).HasForeignKey<ReviewReply>(row => row.ReviewId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ChangedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
