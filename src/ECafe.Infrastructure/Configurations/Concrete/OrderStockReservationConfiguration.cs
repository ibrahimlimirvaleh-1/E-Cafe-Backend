using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class OrderStockReservationConfiguration : DbEntityConfig<OrderStockReservation>
{
    /// <summary>Sifariş sətrinin resept nüsxəsini təkrarsız saxlayır; müsbət miqdar, vəziyyət və tamamlanma bütövlüyünü bazada qoruyur.</summary>
    public override void Configure(EntityTypeBuilder<OrderStockReservation> builder)
    {
        builder.ToTable("order_stock_reservations", "inventory", table =>
        {
            table.HasCheckConstraint("order_stock_reservations_quantity_check", "quantity > 0 AND order_item_quantity > 0");
            table.HasCheckConstraint("order_stock_reservations_released_quantity_ck", "released_quantity >= 0 AND released_quantity <= quantity");
            table.HasCheckConstraint("order_stock_reservations_state_check",
                "(state = 1 AND completed_at IS NULL) OR (state IN (2, 3) AND completed_at IS NOT NULL)");
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("id");
        builder.Property(row => row.RestaurantId).HasColumnName("restaurant_id");
        builder.Property(row => row.OrderId).HasColumnName("order_id");
        builder.Property(row => row.OrderItemId).HasColumnName("order_item_id");
        builder.Property(row => row.ItemId).HasColumnName("item_id");
        builder.Property(row => row.OrderItemQuantity).HasColumnName("order_item_quantity");
        builder.Property(row => row.InventoryItemId).HasColumnName("inventory_item_id");
        builder.Property(row => row.UnitId).HasColumnName("unit_id");
        builder.Property(row => row.Quantity).HasPrecision(18, 6).HasColumnName("quantity");
        builder.Property(row => row.ReleasedQuantity).HasPrecision(18, 6).HasColumnName("released_quantity").HasDefaultValue(0m);
        builder.Property(row => row.State).HasColumnName("state");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at");
        builder.Property(row => row.CompletedAt).HasColumnName("completed_at");
        builder.HasIndex(row => new { row.OrderItemId, row.InventoryItemId }).IsUnique();
        builder.HasIndex(row => new { row.RestaurantId, row.OrderId });
        builder.HasOne<Restaurant>().WithMany().HasForeignKey(row => row.RestaurantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Order>().WithMany().HasForeignKey(row => row.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<OrderItem>().WithMany().HasForeignKey(row => row.OrderItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<InventoryItem>().WithMany().HasForeignKey(row => row.InventoryItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Unit>().WithMany().HasForeignKey(row => row.UnitId).OnDelete(DeleteBehavior.Restrict);
    }
}
