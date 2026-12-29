using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class FloorPlanMarkerConfiguration : IEntityTypeConfiguration<FloorPlanMarker>
{
    public void Configure(EntityTypeBuilder<FloorPlanMarker> builder)
    {
        builder.ToTable("floor_plan_markers", "ops", table =>
            table.HasCheckConstraint("ck_floor_plan_marker_coordinates", "x BETWEEN 0 AND 1 AND y BETWEEN 0 AND 1"));
        builder.HasKey(row => new { row.RestaurantId, row.TableId });
        builder.Property(row => row.RestaurantId).HasColumnName("restaurant_id");
        builder.Property(row => row.TableId).HasColumnName("table_id");
        builder.Property(row => row.X).HasColumnName("x").HasPrecision(7, 6);
        builder.Property(row => row.Y).HasColumnName("y").HasPrecision(7, 6);
        builder.HasOne<RestaurantFloorPlan>().WithMany().HasForeignKey(row => row.RestaurantId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Table>().WithMany().HasForeignKey(row => row.TableId).OnDelete(DeleteBehavior.Cascade);
    }
}
