using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete
{
    public class OrderConfiguration : DbEntityConfig<Order>
    {
        public override void Configure(EntityTypeBuilder<Order> builder)
        {
            builder.HasKey(e => e.Id).HasName("orders_pkey");

            builder.ToTable("orders", "ops", table => table.HasCheckConstraint("orders_commission_snapshot_ck",
                "(commission_waiter_id IS NULL AND commission_rate_percent IS NULL AND commission_accrued_at IS NULL) OR " +
                "(commission_waiter_id IS NOT NULL AND commission_waiter_id > 0 AND commission_rate_percent IS NOT NULL AND " +
                "commission_rate_percent BETWEEN 0 AND 100 AND served_at IS NOT NULL AND " +
                "(commission_accrued_at IS NULL OR commission_accrued_at >= served_at))"));
            builder.Property(e => e.CommissionWaiterId).HasColumnName("commission_waiter_id");
            builder.Property(e => e.CommissionRatePercent).HasPrecision(5, 2).HasColumnName("commission_rate_percent");
            builder.Property(e => e.CommissionAccruedAt).HasColumnName("commission_accrued_at");

            builder.Property(e => e.Id).HasColumnName("id");
            builder.Property(e => e.AcceptedAt).HasColumnName("accepted_at");
            builder.Property(e => e.AcceptedByUserId).HasColumnName("accepted_by_user_id");
            builder.Property(e => e.ClosedAt).HasColumnName("closed_at");
            builder.Property(e => e.CancelledAt).HasColumnName("cancelled_at");
            builder.Property(e => e.CancelledByUserId).HasColumnName("cancelled_by_user_id");
            builder.Property(e => e.CancellationReason).HasMaxLength(500).HasColumnName("cancellation_reason");
            builder.Property(e => e.CustomerUserId).HasColumnName("customer_user_id");
            builder.Property(e => e.Note).HasColumnName("note");
            builder.Property(e => e.CreationRequestId).HasColumnName("creation_request_id");
            builder.Property(e => e.CreationRequestHash).HasMaxLength(64).HasColumnName("creation_request_hash");
            builder.Property(e => e.OpenedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("opened_at");
            builder.Property(e => e.PreparingAt).HasColumnName("preparing_at");
            builder.Property(e => e.PreparingByUserId).HasColumnName("preparing_by_user_id");
            builder.Property(e => e.ReadyAt).HasColumnName("ready_at");
            builder.Property(e => e.ReadyByUserId).HasColumnName("ready_by_user_id");
            builder.Property(e => e.ReservationId).HasColumnName("reservation_id");
            builder.Property(e => e.RestaurantId).HasColumnName("restaurant_id");
            builder.Property(e => e.ScheduledKitchenTime).HasColumnName("scheduled_kitchen_time");
            builder.Property(e => e.SentToKitchenAt).HasColumnName("sent_to_kitchen_at");
            builder.Property(e => e.UsesWaiterPreparation).HasColumnName("uses_waiter_preparation");
            builder.Property(e => e.StockReservedAt).HasColumnName("stock_reserved_at");
            builder.Property(e => e.ServedAt).HasColumnName("served_at");
            builder.Property(e => e.SourceId)
                .HasDefaultValue(1)
                .HasColumnName("source_id");
            builder.Property(e => e.StatusId).HasColumnName("status_id");
            builder.Property(e => e.TableId).HasColumnName("table_id");
            builder.Property(e => e.TableSessionId).HasColumnName("table_session_id");
            builder.Property(e => e.WaiterUserId).HasColumnName("waiter_user_id");

            builder.HasIndex(e => new { e.RestaurantId, e.StatusId, e.ScheduledKitchenTime }, "orders_restaurant_status_scheduled_kitchen_time_idx");
            builder.HasIndex(e => e.TableSessionId, "orders_table_session_id_idx");
            builder.HasIndex(e => new { e.RestaurantId, e.OpenedAt, e.Id }, "orders_dashboard_period_idx")
                .HasFilter("\"IsDeleted\" = false");
            builder.HasIndex(e => new { e.RestaurantId, e.SentToKitchenAt, e.Id }, "orders_kitchen_queue_idx")
                .HasFilter("sent_to_kitchen_at IS NOT NULL AND closed_at IS NULL AND \"IsDeleted\" = false");
            builder.HasIndex(e => new { e.TableSessionId, e.CreationRequestId }, "orders_session_creation_request_uidx")
                .IsUnique();

            builder.HasOne(d => d.CustomerUser).WithMany()
                .HasForeignKey(d => d.CustomerUserId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("orders_customer_user_id_fkey");

            builder.HasOne<User>().WithMany().HasForeignKey(e => e.AcceptedByUserId)
                .OnDelete(DeleteBehavior.SetNull).HasConstraintName("orders_accepted_by_user_id_fkey");
            builder.HasOne<User>().WithMany().HasForeignKey(e => e.PreparingByUserId)
                .OnDelete(DeleteBehavior.SetNull).HasConstraintName("orders_preparing_by_user_id_fkey");
            builder.HasOne<User>().WithMany().HasForeignKey(e => e.ReadyByUserId)
                .OnDelete(DeleteBehavior.SetNull).HasConstraintName("orders_ready_by_user_id_fkey");
            builder.HasOne<User>().WithMany().HasForeignKey(e => e.CancelledByUserId)
                .OnDelete(DeleteBehavior.SetNull).HasConstraintName("orders_cancelled_by_user_id_fkey");

            builder.HasOne(d => d.Reservation).WithMany(p => p.Orders)
                .HasForeignKey(d => d.ReservationId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("orders_reservation_id_fkey");

            builder.HasOne(d => d.Restaurant).WithMany(p => p.Orders)
                .HasForeignKey(d => d.RestaurantId)
                .HasConstraintName("orders_restaurant_id_fkey");

            builder.HasOne(d => d.Status).WithMany(p => p.Orders)
                .HasForeignKey(d => d.StatusId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("orders_status_id_fkey");

            builder.HasOne(d => d.Table).WithMany(p => p.Orders)
                .HasForeignKey(d => d.TableId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("orders_table_id_fkey");

            builder.HasOne(d => d.TableSession).WithMany(p => p.Orders)
                .HasForeignKey(d => d.TableSessionId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("orders_table_session_id_fkey");

            builder.HasOne(d => d.WaiterUser).WithMany(p => p.Orders)
                .HasForeignKey(d => d.WaiterUserId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("orders_waiter_user_id_fkey");
        }
    }
}
