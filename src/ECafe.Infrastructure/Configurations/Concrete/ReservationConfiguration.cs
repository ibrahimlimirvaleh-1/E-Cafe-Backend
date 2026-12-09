using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete
{
    public class ReservationConfiguration : DbEntityConfig<Reservation>
    {
        public override void Configure(EntityTypeBuilder<Reservation> builder)
        {
            builder.HasKey(e => e.Id).HasName("reservations_pkey");

            builder.ToTable("reservations", "ops", table => table.HasCheckConstraint("ck_reservations_arrival_cutoff",
                "reservation_arrival_cutoff_at IS NULL OR reservation_arrival_cutoff_at >= reserved_at"));

            builder.Property(e => e.Id).HasColumnName("id");
            builder.Property(e => e.CompletedAt).HasColumnName("completed_at");
            builder.Property(e => e.CompletedByUserId).HasColumnName("completed_by_user_id");
            builder.Property(e => e.CancelledAt).HasColumnName("cancelled_at");
            builder.Property(e => e.CancelledByUserId).HasColumnName("cancelled_by_user_id");
            builder.Property(e => e.CancelReason)
                .HasMaxLength(500)
                .HasColumnName("cancel_reason");
            builder.Property(e => e.CancellationDeadline).HasColumnName("cancellation_deadline");
            builder.Property(e => e.CancellationGraceDeadlineAt).HasColumnName("cancellation_grace_deadline_at");
            builder.Property(e => e.CancellationWindowMinutes).HasColumnName("cancellation_window_minutes");
            builder.Property(e => e.CheckedInByUserId).HasColumnName("checked_in_by_user_id");
            builder.Property(e => e.ArrivedAt).HasColumnName("arrived_at");
            builder.Property(e => e.ArrivedByUserId).HasColumnName("arrived_by_user_id");
            builder.Property(e => e.WaitingEscalatedAt).HasColumnName("waiting_escalated_at");
            builder.Property(e => e.DepartureReason).HasColumnName("departure_reason");
            builder.HasIndex(e => new { e.StatusId, e.ArrivedAt, e.WaitingEscalatedAt }, "reservations_waiting_lookup_idx");
            builder.Property(e => e.ConfirmedAt).HasColumnName("confirmed_at");
            builder.Property(e => e.CustomerUserId).HasColumnName("customer_user_id");
            builder.Property(e => e.PreselectionRequestId).HasColumnName("preselection_request_id");
            builder.Property(e => e.PreselectionRequestHash).HasColumnName("preselection_request_hash").HasMaxLength(64);
            builder.HasIndex(e => new { e.RestaurantId, e.CustomerUserId, e.PreselectionRequestId })
                .IsUnique().HasFilter("preselection_request_id IS NOT NULL");
            builder.Property(e => e.DepositAmount)
                .HasPrecision(18, 2)
                .HasColumnName("deposit_amount");
            builder.Property(e => e.HoldExpiresAt).HasColumnName("hold_expires_at");
            builder.Property(e => e.RestaurantResponseExpiresAt).HasColumnName("restaurant_response_expires_at");
            builder.Property(e => e.Note).HasColumnName("note");
            builder.Property(e => e.NoShowAt).HasColumnName("no_show_at");
            builder.Property(e => e.NoShowByUserId).HasColumnName("no_show_by_user_id");
            builder.Property(e => e.PaidAt).HasColumnName("paid_at");
            builder.Property(e => e.PaymentSubmittedAt).HasColumnName("payment_submitted_at");
            builder.Property(e => e.PeopleCount).HasColumnName("people_count");
            builder.Property(e => e.RejectedAt).HasColumnName("rejected_at");
            builder.Property(e => e.RejectReason)
                .HasMaxLength(500)
                .HasColumnName("reject_reason");
            builder.Property(e => e.RefundEligible).HasColumnName("refund_eligible");
            builder.Property(e => e.ReservedAt).HasColumnName("reserved_at");
            builder.Property(e => e.ReservationArrivalCutoffAt).HasColumnName("reservation_arrival_cutoff_at");
            builder.Property(e => e.NoShowDeadlineAt).HasColumnName("no_show_deadline_at");
            builder.Property(e => e.MustVacateAt).HasColumnName("must_vacate_at");
            builder.Property(e => e.RestaurantId).HasColumnName("restaurant_id");
            builder.Property(e => e.SeatedAt).HasColumnName("seated_at");
            builder.Property(e => e.StatusId).HasColumnName("status_id");
            builder.Property(e => e.TableId).HasColumnName("table_id");
            builder.Property(e => e.WaiterUserId).HasColumnName("waiter_user_id");

            builder.HasIndex(e => new { e.RestaurantId, e.TableId, e.StatusId, e.ReservedAt }, "reservations_availability_lookup_idx");
            builder.HasIndex(e => e.HoldExpiresAt, "reservations_hold_expires_at_idx");
            builder.HasIndex(e => new { e.RestaurantId, e.ReservedAt, e.Id }, "reservations_dashboard_period_idx")
                .HasFilter("\"IsDeleted\" = false");
            builder.HasIndex(e => e.RestaurantResponseExpiresAt, "reservations_restaurant_response_expires_at_idx");

            builder.HasOne(d => d.CustomerUser).WithMany(p => p.Reservations)
                .HasForeignKey(d => d.CustomerUserId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("reservations_customer_user_id_fkey");

            builder.HasOne(d => d.CheckedInByUser).WithMany()
                .HasForeignKey(d => d.CheckedInByUserId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("reservations_checked_in_by_user_id_fkey");

            builder.HasOne(d => d.ArrivedByUser).WithMany()
                .HasForeignKey(d => d.ArrivedByUserId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("reservations_arrived_by_user_id_fkey");

            builder.HasOne(d => d.CancelledByUser).WithMany()
                .HasForeignKey(d => d.CancelledByUserId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("reservations_cancelled_by_user_id_fkey");

            builder.HasOne(d => d.NoShowByUser).WithMany()
                .HasForeignKey(d => d.NoShowByUserId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("reservations_no_show_by_user_id_fkey");

            builder.HasOne(d => d.CompletedByUser).WithMany()
                .HasForeignKey(d => d.CompletedByUserId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("reservations_completed_by_user_id_fkey");

            builder.HasOne(d => d.Restaurant).WithMany(p => p.Reservations)
                .HasForeignKey(d => d.RestaurantId)
                .HasConstraintName("reservations_restaurant_id_fkey");

            builder.HasOne(d => d.Status).WithMany(p => p.Reservations)
                .HasForeignKey(d => d.StatusId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("reservations_status_id_fkey");

            builder.HasOne(d => d.Table).WithMany(p => p.Reservations)
                .HasForeignKey(d => d.TableId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("reservations_table_id_fkey");

            builder.HasOne(d => d.WaiterUser).WithMany()
                .HasForeignKey(d => d.WaiterUserId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("reservations_waiter_user_id_fkey");
        }
    }
}
