using ECafe.Domain.Entities;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class RestaurantCampaignConfiguration : IEntityTypeConfiguration<RestaurantCampaign>
{
    public void Configure(EntityTypeBuilder<RestaurantCampaign> builder)
    {
        builder.ToTable("restaurant_campaigns", "core", table =>
        {
            table.HasCheckConstraint("campaign_version_positive", "\"Version\" > 0");
            table.HasCheckConstraint("campaign_publication_consistent", "\"IsPublished\" = (\"PublishedAt\" IS NOT NULL)");
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Title).HasMaxLength(RestaurantCampaignPolicy.MaximumTitleLength).IsRequired();
        builder.Property(row => row.Body).HasMaxLength(RestaurantCampaignPolicy.MaximumBodyLength).IsRequired();
        builder.Property(row => row.CreationFingerprint).HasMaxLength(64).IsRequired();
        builder.Property(row => row.Version).IsConcurrencyToken();
        builder.HasIndex(row => new { row.RestaurantId, row.RequestId }).IsUnique();
        builder.HasIndex(row => new { row.RestaurantId, row.IsPublished, row.Id });
        builder.HasOne(row => row.Restaurant).WithMany().HasForeignKey(row => row.RestaurantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(row => row.ImageFile).WithMany(file => file.RestaurantCampaigns)
            .HasForeignKey(row => row.ImageFileId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => row.ImageFileId).IsUnique();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.UpdatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
