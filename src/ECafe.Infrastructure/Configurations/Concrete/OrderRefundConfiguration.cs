using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class OrderRefundConfiguration : IEntityTypeConfiguration<OrderRefund>
{
    /// <summary>Maliyyə qeydini ilkin ödənişə bağlayır; UUID replay və eyni ödənişdə iki aktiv refund DB-də də bloklanır.</summary>
    public void Configure(EntityTypeBuilder<OrderRefund> builder)
    {
        builder.ToTable("order_refunds", "billing", table =>
        {
            table.HasCheckConstraint("order_refunds_amount_check", "\"Amount\" > 0");
            table.HasCheckConstraint("order_refunds_state_check", "\"State\" IN (1,2,3,4)");
            table.HasCheckConstraint("order_refunds_test_check", "\"IsTest\" = TRUE");
            table.HasCheckConstraint("order_refunds_completion_check", "(\"State\" IN (3,4)) = (\"CompletedAt\" IS NOT NULL)");
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Amount).HasPrecision(10, 2);
        builder.Property(row => row.RequestHash).HasMaxLength(64).IsRequired();
        builder.Property(row => row.QuoteFingerprint).HasMaxLength(64).IsRequired();
        builder.Property(row => row.Reason).HasMaxLength(500).IsRequired();
        builder.Property(row => row.ManagerNote).HasMaxLength(500).IsRequired();
        builder.Property(row => row.CurrencyCode).HasMaxLength(3).IsRequired();
        builder.Property(row => row.ProviderReference).HasMaxLength(100).IsRequired();
        builder.HasIndex(row => new { row.RestaurantId, row.RequestId }).IsUnique();
        builder.HasIndex(row => row.SourcePaymentId, "order_refunds_one_active_payment").IsUnique().HasFilter("\"State\" IN (1,2)");
        builder.HasIndex(row => new { row.RestaurantId, row.OrderId, row.RequestedAt });
        builder.HasOne<Payment>().WithMany().HasForeignKey(row => row.SourcePaymentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Order>().WithMany().HasForeignKey(row => row.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TableSession>().WithMany().HasForeignKey(row => row.TableSessionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Restaurant>().WithMany().HasForeignKey(row => row.RestaurantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(row => row.Lines).WithOne().HasForeignKey(line => line.OrderRefundId).OnDelete(DeleteBehavior.Restrict);
    }
}
