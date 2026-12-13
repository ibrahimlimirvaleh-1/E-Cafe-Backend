using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class ReservationOrderConversionConfiguration : IEntityTypeConfiguration<ReservationOrderConversion>
{
    public void Configure(EntityTypeBuilder<ReservationOrderConversion> b)
    {
        b.ToTable("reservation_order_conversions", "ops");
        b.HasKey(row => row.Id);
        b.Property(row => row.Id).HasColumnName("id");
        b.Property(row => row.ReservationId).HasColumnName("reservation_id");
        b.Property(row => row.OrderId).HasColumnName("order_id");
        b.Property(row => row.ConsentId).HasColumnName("consent_id");
        b.Property(row => row.TableSessionId).HasColumnName("table_session_id");
        b.Property(row => row.ActorUserId).HasColumnName("actor_user_id");
        b.Property(row => row.RequestId).HasColumnName("request_id");
        b.Property(row => row.RequestHash).HasColumnName("request_hash").HasMaxLength(64).IsRequired();
        b.Property(row => row.CreatedAt).HasColumnName("created_at");
        b.HasIndex(row => row.ReservationId).IsUnique();
        b.HasIndex(row => row.OrderId).IsUnique();
        b.HasIndex(row => row.ConsentId).IsUnique();
        b.HasOne<Reservation>().WithMany().HasForeignKey(row => row.ReservationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(row => row.Order).WithMany().HasForeignKey(row => row.OrderId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(row => row.Consent).WithMany().HasForeignKey(row => row.ConsentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<TableSession>().WithMany().HasForeignKey(row => row.TableSessionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(row => row.ActorUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
