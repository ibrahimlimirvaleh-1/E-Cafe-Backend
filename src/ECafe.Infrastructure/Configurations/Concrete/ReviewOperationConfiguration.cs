using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class ReviewOperationConfiguration : IEntityTypeConfiguration<ReviewOperation>
{
    /// <summary>Eyni istifadəçinin UUID niyyətini bir dəfə saxlayır; retry silinmiş rəyi və ürək toggle-unu yenidən tətbiq etmir.</summary>
    public void Configure(EntityTypeBuilder<ReviewOperation> builder)
    {
        builder.ToTable("review_operations", "review");
        builder.HasKey(row => new { row.UserId, row.RequestId });
        builder.Property(row => row.Kind).HasMaxLength(32).IsRequired();
        builder.Property(row => row.Fingerprint).HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Review>().WithMany().HasForeignKey(row => row.ReviewId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ReviewVisitState>().WithMany().HasForeignKey(row => row.TableSessionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Restaurant>().WithMany().HasForeignKey(row => row.RestaurantId).OnDelete(DeleteBehavior.Restrict);
    }
}
