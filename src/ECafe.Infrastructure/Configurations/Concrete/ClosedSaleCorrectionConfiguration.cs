using ECafe.Domain.Entities;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class ClosedSaleCorrectionConfiguration : IEntityTypeConfiguration<ClosedSaleCorrection>
{
    public void Configure(EntityTypeBuilder<ClosedSaleCorrection> builder)
    {
        builder.ToTable("closed_sale_corrections", "ops", table =>
        {
            table.HasCheckConstraint("closed_sale_correction_amounts_ck",
                "quantity > 0 AND expected_remaining_quantity >= quantity AND sales_reduction > 0 AND commission_rate BETWEEN 0 AND 100 AND commission_reduction = sales_reduction * commission_rate / 100");
            table.HasCheckConstraint("closed_sale_correction_reason_ck",
                $"kind IN ('{ClosedSaleCorrectionPolicy.WrongSale}', '{ClosedSaleCorrectionPolicy.DuplicateSale}') AND length(btrim(reason)) > 0 AND request_id <> '00000000-0000-0000-0000-000000000000'::uuid");
        });
        builder.HasKey(row => row.Id);
        builder.HasIndex(row => new { row.ActorUserId, row.RequestId }).IsUnique();
        builder.HasIndex(row => new { row.RestaurantId, row.RecordedAtUtc, row.Id });
        builder.Property(row => row.Id).HasColumnName("id");
        builder.Property(row => row.RequestId).HasColumnName("request_id");
        builder.Property(row => row.ActorUserId).HasColumnName("actor_user_id");
        builder.Property(row => row.RestaurantId).HasColumnName("restaurant_id");
        builder.Property(row => row.TableSessionId).HasColumnName("table_session_id");
        builder.Property(row => row.OrderId).HasColumnName("order_id");
        builder.Property(row => row.OrderItemId).HasColumnName("order_item_id");
        builder.Property(row => row.SalesWaiterId).HasColumnName("sales_waiter_id");
        builder.Property(row => row.Quantity).HasColumnName("quantity");
        builder.Property(row => row.ExpectedRemainingQuantity).HasColumnName("expected_remaining_quantity");
        builder.Property(row => row.SalesReduction).HasColumnName("sales_reduction").HasPrecision(10, 2);
        builder.Property(row => row.CommissionRate).HasColumnName("commission_rate").HasPrecision(5, 2);
        builder.Property(row => row.CommissionReduction).HasColumnName("commission_reduction").HasPrecision(16, 6);
        builder.Property(row => row.Kind).HasColumnName("kind").HasMaxLength(16);
        builder.Property(row => row.Reason).HasColumnName("reason").HasMaxLength(ClosedSaleCorrectionPolicy.MaximumReasonLength);
        builder.Property(row => row.RecordedAtUtc).HasColumnName("recorded_at_utc");
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.SalesWaiterId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Restaurant>().WithMany().HasForeignKey(row => row.RestaurantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TableSession>().WithMany().HasForeignKey(row => row.TableSessionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Order>().WithMany().HasForeignKey(row => row.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<OrderItem>().WithMany().HasForeignKey(row => row.OrderItemId).OnDelete(DeleteBehavior.Restrict);
    }
}
