using ECafe.Domain.Constants;
using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete
{
    public class PaymentConfiguration : DbEntityConfig<Payment>
    {
        public override void Configure(EntityTypeBuilder<Payment> builder)
        {
            builder.HasKey(e => e.Id).HasName("payments_pkey");

            builder.ToTable("payments", "billing", table => table.HasCheckConstraint("payments_session_bill_link_check",
                "(table_session_id IS NULL AND bill_fingerprint IS NULL) OR (table_session_id IS NOT NULL AND reservation_id IS NULL AND order_id IS NULL AND bill_fingerprint IS NOT NULL)"));

            builder.Property(e => e.Id).HasColumnName("id");
            builder.Property(e => e.Amount)
                .HasPrecision(10, 2)
                .HasColumnName("amount");
            builder.Property(e => e.IsManual).HasColumnName("is_manual").HasDefaultValue(false);
            builder.Property(e => e.ManualRequestId).HasColumnName("manual_request_id");
            builder.Property(e => e.CashReceivedAmount).HasColumnName("cash_received_amount").HasPrecision(10, 2);
            builder.HasIndex(e => new { e.CreatedByUserId, e.ManualRequestId, e.PaymentMethodId })
                .IsUnique().HasFilter("manual_request_id IS NOT NULL");
            builder.ToTable("payments", "billing", table => table.HasCheckConstraint("payments_manual_record_check",
                "(NOT is_manual AND manual_request_id IS NULL AND cash_received_amount IS NULL) OR " +
                "(is_manual AND manual_request_id IS NOT NULL AND manual_request_id <> '00000000-0000-0000-0000-000000000000'::uuid " +
                "AND table_session_id IS NOT NULL AND created_by_user_id IS NOT NULL AND amount > 0 " +
                "AND provider_name IS NULL AND provider_ref IS NULL AND payment_status_id = 3002 AND paid_at IS NOT NULL " +
                "AND ((payment_method_id = 4001 AND cash_received_amount IS NOT NULL AND cash_received_amount >= amount) OR (payment_method_id = 4002 AND cash_received_amount IS NULL)))"));
            builder.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            builder.Property(e => e.CreatedByUserId).HasColumnName("created_by_user_id");
            builder.Property(e => e.OrderId).HasColumnName("order_id");
            builder.Property(e => e.TableSessionId).HasColumnName("table_session_id");
            builder.HasIndex(e => e.TableSessionId).HasDatabaseName("IX_payments_table_session_id");
            builder.Property(e => e.BillFingerprint).HasMaxLength(64).HasColumnName("bill_fingerprint");
            builder.Property(e => e.OrderLineSnapshotJson).HasColumnName("order_line_snapshot").HasColumnType("jsonb");
            builder.HasOne(e => e.TableSession).WithMany(e => e.Payments)
                .HasForeignKey(e => e.TableSessionId).OnDelete(DeleteBehavior.Restrict);
            builder.HasIndex(e => e.TableSessionId, "payments_pending_session_key").IsUnique()
                .HasFilter("table_session_id IS NOT NULL AND payment_status_id = 3001 AND NOT \"IsDeleted\"");
            builder.Property(e => e.PaidAt).HasColumnName("paid_at");
            builder.Property(e => e.RefundedAt).HasColumnName("refunded_at");
            builder.Property(e => e.PaymentMethodId).HasColumnName("payment_method_id");
            builder.Property(e => e.PaymentStatusId).HasColumnName("payment_status_id");
            builder.Property(e => e.ProviderRef).HasColumnName("provider_ref");
            builder.Property(e => e.ProviderName).HasMaxLength(40).HasColumnName("provider_name");
            builder.Property(e => e.IsTest).HasColumnName("is_test");
            builder.HasIndex(e => new { e.RestaurantId, e.IsTest, e.PaidAt, e.Id }, "payments_dashboard_receipts_idx")
                .HasFilter("paid_at IS NOT NULL AND \"IsDeleted\" = false");
            builder.Property(e => e.CurrencyCode).HasMaxLength(3).HasDefaultValue(CurrencyCodes.Azn).HasColumnName("currency_code");
            builder.Property(e => e.CheckoutKey).HasMaxLength(36).HasColumnName("checkout_key");
            builder.Property(e => e.CheckoutUrl).HasMaxLength(2048).HasColumnName("checkout_url");
            builder.Property(e => e.CheckoutExpiresAt).HasColumnName("checkout_expires_at");
            builder.Property(e => e.ProviderStatus).HasColumnName("provider_status");
            builder.Property(e => e.RequiresRefund).HasColumnName("requires_refund");
            builder.HasIndex(e => e.CreatedByUserId).HasDatabaseName("IX_payments_created_by_user_id");
            builder.HasIndex(e => e.ReservationId).HasDatabaseName("IX_payments_reservation_id");
            builder.HasIndex(e => new { e.CreatedByUserId, e.CheckoutKey }, "payments_customer_checkout_key")
                .IsUnique().HasFilter("checkout_key IS NOT NULL");
            builder.HasIndex(e => new { e.ProviderName, e.ProviderRef }, "payments_provider_reference_key")
                .IsUnique().HasFilter("provider_name IS NOT NULL AND provider_ref IS NOT NULL");
            builder.HasIndex(e => e.ReservationId, "payments_pending_reservation_key")
                .IsUnique().HasFilter("reservation_id IS NOT NULL AND provider_name IS NOT NULL AND payment_status_id = 3001 AND NOT \"IsDeleted\"");
            builder.Property(e => e.ReservationId).HasColumnName("reservation_id");
            builder.Property(e => e.RestaurantId).HasColumnName("restaurant_id");
            builder.HasIndex(e => e.RestaurantId).HasDatabaseName("IX_payments_restaurant_id");

            builder.HasOne(d => d.CreatedByUser).WithMany(p => p.Payments)
                .HasForeignKey(d => d.CreatedByUserId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("payments_created_by_user_id_fkey");

            builder.HasOne(d => d.Order).WithMany(p => p.Payments)
                .HasForeignKey(d => d.OrderId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("payments_order_id_fkey");

            builder.HasOne(d => d.PaymentMethod).WithMany(p => p.PaymentPaymentMethods)
                .HasForeignKey(d => d.PaymentMethodId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("payments_payment_method_id_fkey");

            builder.HasOne(d => d.PaymentStatus).WithMany(p => p.PaymentPaymentStatuses)
                .HasForeignKey(d => d.PaymentStatusId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("payments_payment_status_id_fkey");

            builder.HasOne(d => d.Reservation).WithMany(p => p.Payments)
                .HasForeignKey(d => d.ReservationId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("payments_reservation_id_fkey");

            builder.HasOne(d => d.Restaurant).WithMany(p => p.Payments)
                .HasForeignKey(d => d.RestaurantId)
                .HasConstraintName("payments_restaurant_id_fkey");
        }
    }
}
