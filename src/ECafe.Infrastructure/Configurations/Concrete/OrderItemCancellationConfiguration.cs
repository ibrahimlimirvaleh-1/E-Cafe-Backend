using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class OrderItemCancellationConfiguration : IEntityTypeConfiguration<OrderItemCancellation>
{
    public void Configure(EntityTypeBuilder<OrderItemCancellation> builder)
    {
        builder.ToTable("order_item_cancellations", "ops");
        builder.HasKey(row => new { row.RestaurantId, row.RequestId });
        builder.Property(row => row.Reason).HasMaxLength(500).IsRequired();
        builder.Property(row => row.SelectedItemsJson).HasColumnType("jsonb").IsRequired();
        builder.HasIndex(row => new { row.RestaurantId, row.OrderId });
        builder.HasOne<Order>().WithMany().HasForeignKey(row => row.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Restaurant>().WithMany().HasForeignKey(row => row.RestaurantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ActorId).OnDelete(DeleteBehavior.Restrict);
    }
}
