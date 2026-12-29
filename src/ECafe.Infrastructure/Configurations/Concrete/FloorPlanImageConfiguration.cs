using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class FloorPlanImageConfiguration : IEntityTypeConfiguration<FloorPlanImage>
{
    public void Configure(EntityTypeBuilder<FloorPlanImage> builder)
    {
        builder.ToTable("floor_plan_images", "ops", table =>
        {
            table.HasCheckConstraint("ck_floor_plan_image_dimensions", "width > 0 AND height > 0");
            table.HasCheckConstraint("ck_floor_plan_image_raster", "octet_length(raster) > 0 AND octet_length(raster) <= 10485760");
            table.HasCheckConstraint("ck_floor_plan_image_mime", "content_type IN ('image/jpeg', 'image/png', 'image/webp')");
        });
        builder.HasKey(row => row.RestaurantId);
        builder.Property(row => row.RestaurantId).HasColumnName("restaurant_id").ValueGeneratedNever();
        builder.Property(row => row.Raster).HasColumnName("raster").IsRequired();
        builder.Property(row => row.ContentType).HasColumnName("content_type").HasMaxLength(32);
        builder.Property(row => row.Width).HasColumnName("width");
        builder.Property(row => row.Height).HasColumnName("height");
    }
}
