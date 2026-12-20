using ECafe.Domain.Entities;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class ProductAnnouncementConfiguration : IEntityTypeConfiguration<ProductAnnouncement>
{
    public void Configure(EntityTypeBuilder<ProductAnnouncement> builder)
    {
        builder.ToTable("product_announcements", "platform", table => table.HasCheckConstraint("announcement_version_positive", "\"Version\" > 0"));
        builder.HasKey(value => value.Id);
        builder.Property(value => value.Id).UseIdentityByDefaultColumn().HasIdentityOptions(startValue: 2);
        builder.Property(value => value.Destination).HasMaxLength(40).IsRequired();
        builder.Property(value => value.TargetPath).HasMaxLength(AnnouncementInternalPath.MaximumLength);
        builder.HasOne(value => value.Restaurant).WithMany().HasForeignKey(value => value.RestaurantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(value => value.ImageFile).WithMany(value => value.ProductAnnouncements).HasForeignKey(value => value.ImageFileId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(value => new { value.PublishedAtUtc, value.Id });
        builder.HasMany(value => value.Texts).WithOne().HasForeignKey(value => value.AnnouncementId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(value => value.Roles).WithOne().HasForeignKey(value => value.AnnouncementId).OnDelete(DeleteBehavior.Cascade);
        builder.HasData(new ProductAnnouncement { Id = 1, Version = 1, Destination = ProductAnnouncementPolicy.CustomerProfile,
            CreatedAt = new DateTime(2026, 11, 23, 0, 0, 0, DateTimeKind.Utc), CreatedBy = "system" });
    }
}
