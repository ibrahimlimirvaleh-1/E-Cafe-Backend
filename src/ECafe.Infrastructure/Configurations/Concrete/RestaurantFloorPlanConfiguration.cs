using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class RestaurantFloorPlanConfiguration : IEntityTypeConfiguration<RestaurantFloorPlan>
{
    public void Configure(EntityTypeBuilder<RestaurantFloorPlan> builder)
    {
        builder.ToTable("restaurant_floor_plans", "ops", table =>
            table.HasCheckConstraint("ck_floor_plan_version", "version > 0"));
        builder.HasKey(row => row.RestaurantId);
        builder.Property(row => row.RestaurantId).HasColumnName("restaurant_id").ValueGeneratedNever();
        builder.Property(row => row.Enabled).HasColumnName("enabled");
        builder.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        builder.HasOne(row => row.Restaurant).WithOne().HasForeignKey<RestaurantFloorPlan>(row => row.RestaurantId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(row => row.Image).WithOne().HasForeignKey<FloorPlanImage>(row => row.RestaurantId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
