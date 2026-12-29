using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class FloorPlanOperationConfiguration : IEntityTypeConfiguration<FloorPlanOperation>
{
    public void Configure(EntityTypeBuilder<FloorPlanOperation> builder)
    {
        builder.ToTable("floor_plan_operations", "ops");
        builder.HasKey(row => new { row.ActorUserId, row.RequestId });
        builder.Property(row => row.ActorUserId).HasColumnName("actor_user_id");
        builder.Property(row => row.RequestId).HasColumnName("request_id");
        builder.Property(row => row.RestaurantId).HasColumnName("restaurant_id");
        builder.Property(row => row.Kind).HasColumnName("kind").HasMaxLength(16);
        builder.Property(row => row.Fingerprint).HasColumnName("fingerprint").HasMaxLength(64);
        builder.Property(row => row.Version).HasColumnName("version");
        builder.Property(row => row.Enabled).HasColumnName("enabled");
        builder.Property(row => row.HasPlan).HasColumnName("has_plan");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at");
    }
}
