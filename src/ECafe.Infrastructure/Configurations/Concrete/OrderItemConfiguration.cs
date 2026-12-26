using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete
{
    public class OrderItemConfiguration : DbEntityConfig<OrderItem>
    {
        public override void Configure(EntityTypeBuilder<OrderItem> builder)
        {
            builder.HasKey(e => e.Id).HasName("order_items_pkey");

            builder.ToTable("order_items", "ops", table =>
            {
                table.HasCheckConstraint("order_items_cancelled_quantity_ck",
                    "cancelled_quantity >= 0 AND cancelled_quantity <= quantity AND (consumed_quantity_snapshot IS NULL OR consumed_quantity_snapshot BETWEEN 0 AND quantity)");
                table.HasCheckConstraint("order_items_commission_basis_ck",
                    "commission_basis_at_serving IS NULL OR commission_basis_at_serving >= 0");
            });
            builder.Property(e => e.CommissionBasisAtServing).HasPrecision(10, 2).HasColumnName("commission_basis_at_serving");
            builder.Property(e => e.CancelledQuantity).HasColumnName("cancelled_quantity").HasDefaultValue(0);
            builder.Property(e => e.ConsumedQuantitySnapshot).HasColumnName("consumed_quantity_snapshot");

            builder.Property(e => e.Id).HasColumnName("id");
            builder.Property(e => e.ItemId).HasColumnName("item_id");
            builder.Property(e => e.LineTotal)
                .HasPrecision(10, 2)
                .HasColumnName("line_total");
            builder.Property(e => e.IngredientCostSnapshot).HasPrecision(36, InventoryCostPolicy.AmountScale)
                .HasColumnName("ingredient_cost_snapshot");
            builder.Property(e => e.Note).HasColumnName("note");
            builder.Property(e => e.NameSnapshot)
                .HasMaxLength(200)
                .HasColumnName("name_snapshot");
            builder.Property(e => e.OrderId).HasColumnName("order_id");
            builder.Property(e => e.Quantity).HasColumnName("quantity");
            builder.Property(e => e.StatusId).HasColumnName("status_id");
            builder.Property(e => e.UnitPrice)
                .HasPrecision(10, 2)
                .HasColumnName("unit_price");
            builder.Property(e => e.UnitPriceSnapshot)
                .HasPrecision(10, 2)
                .HasColumnName("unit_price_snapshot");

            builder.HasOne(d => d.Item).WithMany(p => p.OrderItems)
                .HasForeignKey(d => d.ItemId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("order_items_item_id_fkey");

            builder.HasOne(d => d.Order).WithMany(p => p.OrderItems)
                .HasForeignKey(d => d.OrderId)
                .HasConstraintName("order_items_order_id_fkey");

            builder.HasOne(d => d.Status).WithMany()
                .HasForeignKey(d => d.StatusId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("order_items_status_id_fkey");

        }
    }
}
