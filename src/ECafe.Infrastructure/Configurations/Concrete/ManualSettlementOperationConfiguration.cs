using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class ManualSettlementOperationConfiguration : IEntityTypeConfiguration<ManualSettlementOperation>
{
    public void Configure(EntityTypeBuilder<ManualSettlementOperation> builder)
    {
        builder.ToTable("manual_settlement_operations", "billing");
        builder.HasKey(row => new { row.ActorUserId, row.RequestId });
        builder.Property(row => row.ActorUserId).HasColumnName("actor_user_id");
        builder.Property(row => row.RequestId).HasColumnName("request_id");
        builder.Property(row => row.RestaurantId).HasColumnName("restaurant_id");
        builder.Property(row => row.TableSessionId).HasColumnName("table_session_id");
        builder.Property(row => row.Body).HasColumnName("body").HasColumnType("jsonb");
        builder.Property(row => row.Result).HasColumnName("result").HasColumnType("jsonb");
        builder.Property(row => row.RecordedAtUtc).HasColumnName("recorded_at_utc");
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Restaurant>().WithMany().HasForeignKey(row => row.RestaurantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TableSession>().WithMany().HasForeignKey(row => row.TableSessionId).OnDelete(DeleteBehavior.Restrict);
    }
}
