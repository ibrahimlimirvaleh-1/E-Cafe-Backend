using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class OrderRefundLineConfiguration : IEntityTypeConfiguration<OrderRefundLine>
{
    /// <summary>Seçilmiş məhsulun say və məbləğ snapshotunu saxlayır; sifariş miqdarını və stoku dəyişmir.</summary>
    public void Configure(EntityTypeBuilder<OrderRefundLine> builder)
    {
        builder.ToTable("order_refund_lines", "billing", table =>
            table.HasCheckConstraint("order_refund_lines_amount_quantity_check", "\"Quantity\" > 0 AND \"Amount\" > 0"));
        builder.HasKey(row => new { row.OrderRefundId, row.OrderItemId });
        builder.Property(row => row.Amount).HasPrecision(10, 2);
        builder.Property(row => row.NameSnapshot).HasMaxLength(500).IsRequired();
        builder.HasOne<OrderItem>().WithMany().HasForeignKey(row => row.OrderItemId).OnDelete(DeleteBehavior.Restrict);
    }
}
