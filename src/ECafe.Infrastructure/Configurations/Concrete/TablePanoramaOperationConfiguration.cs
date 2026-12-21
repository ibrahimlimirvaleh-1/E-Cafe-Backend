using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class TablePanoramaOperationConfiguration : IEntityTypeConfiguration<TablePanoramaOperation>
{
    public void Configure(EntityTypeBuilder<TablePanoramaOperation> builder)
    {
        builder.ToTable("table_panorama_operations", "ops");
        builder.HasKey(row => new { row.ActorUserId, row.RequestId });
        builder.Property(row => row.ActorUserId).HasColumnName("actor_user_id");
        builder.Property(row => row.RequestId).HasColumnName("request_id");
        builder.Property(row => row.RestaurantId).HasColumnName("restaurant_id");
        builder.Property(row => row.TableId).HasColumnName("table_id");
        builder.Property(row => row.Kind).HasColumnName("kind").HasMaxLength(16);
        builder.Property(row => row.Body).HasColumnName("body").HasMaxLength(256);
        builder.Property(row => row.Version).HasColumnName("version");
        builder.Property(row => row.Enabled).HasColumnName("enabled");
        builder.Property(row => row.HasPanorama).HasColumnName("has_panorama");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at");
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Restaurant>().WithMany().HasForeignKey(row => row.RestaurantId).OnDelete(DeleteBehavior.Restrict);
    }
}
