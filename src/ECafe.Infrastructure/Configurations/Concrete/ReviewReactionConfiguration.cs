using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class ReviewReactionConfiguration : IEntityTypeConfiguration<ReviewReaction>
{
    /// <summary>Hər müəllif–rəy cütündə bir reaksiya saxlayır; götürülmüş ürəyin versiyası ABA yazısını bloklayır.</summary>
    public void Configure(EntityTypeBuilder<ReviewReaction> builder)
    {
        builder.ToTable("review_reactions", "review");
        builder.HasKey(row => new { row.ReviewId, row.UserId });
        builder.Property(row => row.Version).IsConcurrencyToken();
        builder.HasOne(row => row.Review).WithMany(row => row.Reactions).HasForeignKey(row => row.ReviewId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
