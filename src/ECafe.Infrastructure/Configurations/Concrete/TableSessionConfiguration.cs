using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete
{
    public class TableSessionConfiguration : DbEntityConfig<TableSession>
    {
        public override void Configure(EntityTypeBuilder<TableSession> builder)
        {
            builder.HasKey(e => e.Id).HasName("table_sessions_pkey");

            builder.ToTable("table_sessions", "ops", table =>
            {
                table.HasCheckConstraint("table_sessions_people_count_check", "people_count IS NULL OR people_count BETWEEN 1 AND 100");
                table.HasCheckConstraint("table_sessions_walk_in_terms_check",
                    "opening_request_id IS NULL OR (opening_request_id <> '00000000-0000-0000-0000-000000000000'::uuid AND reservation_id IS NULL AND customer_user_id IS NULL AND waiter_user_id IS NOT NULL AND people_count IS NOT NULL AND must_vacate_at IS NOT NULL AND must_vacate_at > opened_at)");
            });
            builder.HasIndex(e => new { e.RestaurantId, e.OpeningRequestId }, "table_sessions_opening_request_uidx").IsUnique();

            builder.HasIndex(e => new { e.RestaurantId, e.TableId, e.StatusId }, "table_sessions_restaurant_table_status_idx");
            builder.HasIndex(e => new { e.RestaurantId, e.TableId }, "ux_table_sessions_open_table")
                .IsUnique()
                .HasFilter("status_id = 7001 AND \"IsDeleted\" = false");
            builder.HasIndex(e => e.ReservationId, "table_sessions_reservation_id_idx");
            builder.HasIndex(e => e.WaiterUserId, "table_sessions_waiter_user_id_idx");
            builder.HasIndex(e => e.CustomerUserId, "table_sessions_customer_user_id_idx");

            builder.Property(e => e.Id).HasColumnName("id");
            builder.Property(e => e.RestaurantId).HasColumnName("restaurant_id");
            builder.Property(e => e.TableId).HasColumnName("table_id");
            builder.Property(e => e.CustomerUserId).HasColumnName("customer_user_id");
            builder.Property(e => e.WaiterUserId).HasColumnName("waiter_user_id");
            builder.Property(e => e.ReservationId).HasColumnName("reservation_id");
            builder.Property(e => e.OpeningRequestId).HasColumnName("opening_request_id");
            builder.Property(e => e.PeopleCount).HasColumnName("people_count");
            builder.Property(e => e.MustVacateAt).HasColumnName("must_vacate_at");
            builder.Property(e => e.StatusId).HasColumnName("status_id");
            builder.Property(e => e.OpenedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("opened_at");
            builder.Property(e => e.ClosedAt).HasColumnName("closed_at");
            builder.Property(e => e.CloseReviewDueAt).HasColumnName("close_review_due_at");
            builder.Property(e => e.CloseReviewNotifiedAt).HasColumnName("close_review_notified_at");
            builder.Property(e => e.CloseReviewConfirmedAt).HasColumnName("close_review_confirmed_at");
            builder.Property(e => e.CloseReviewConfirmedByUserId).HasColumnName("close_review_confirmed_by_user_id");
            builder.Property(e => e.CloseReviewReason).HasColumnName("close_review_reason").HasMaxLength(500);
            builder.HasIndex(e => new { e.CloseReviewNotifiedAt, e.CloseReviewDueAt }, "table_sessions_close_review_idx")
                .HasFilter("status_id = 7001 AND closed_at IS NULL AND \"IsDeleted\" = false");
            builder.Property(e => e.Note).HasColumnName("note");

            builder.HasOne(e => e.Restaurant)
                .WithMany(e => e.TableSessions)
                .HasForeignKey(e => e.RestaurantId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("table_sessions_restaurant_id_fkey");

            builder.HasOne(e => e.Table)
                .WithMany(e => e.TableSessions)
                .HasForeignKey(e => e.TableId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("table_sessions_table_id_fkey");

            builder.HasOne(e => e.CustomerUser)
                .WithMany()
                .HasForeignKey(e => e.CustomerUserId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("table_sessions_customer_user_id_fkey");

            builder.HasOne(e => e.WaiterUser)
                .WithMany()
                .HasForeignKey(e => e.WaiterUserId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("table_sessions_waiter_user_id_fkey");

            builder.HasOne(e => e.Reservation)
                .WithMany(e => e.TableSessions)
                .HasForeignKey(e => e.ReservationId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("table_sessions_reservation_id_fkey");

            builder.HasOne(e => e.Status)
                .WithMany(e => e.TableSessions)
                .HasForeignKey(e => e.StatusId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("table_sessions_status_id_fkey");
        }
    }
}
