using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class ReservationProductConsentConfiguration : IEntityTypeConfiguration<ReservationProductConsent>
{
    public void Configure(EntityTypeBuilder<ReservationProductConsent> b)
    {
        b.ToTable("reservation_product_consents", "ops");
        b.HasKey(row => row.Id);
        b.Property(row => row.Id).HasColumnName("id");
        b.Property(row => row.ReservationId).HasColumnName("reservation_id");
        b.Property(row => row.OfferId).HasColumnName("offer_id");
        b.Property(row => row.RequestId).HasColumnName("request_id");
        b.Property(row => row.RequestHash).HasColumnName("request_hash").HasMaxLength(64).IsRequired();
        b.Property(row => row.ActorUserId).HasColumnName("actor_user_id");
        b.Property(row => row.AcceptedAt).HasColumnName("accepted_at");
        b.HasIndex(row => row.OfferId).IsUnique();
        b.HasIndex(row => new { row.ReservationId, row.RequestId }).IsUnique();
        b.HasOne(row => row.Reservation).WithMany().HasForeignKey(row => row.ReservationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(row => row.Offer).WithMany().HasForeignKey(row => row.OfferId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(row => row.ActorUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
