using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class ReservationProductOfferConfiguration : IEntityTypeConfiguration<ReservationProductOffer>
{
    public void Configure(EntityTypeBuilder<ReservationProductOffer> b)
    {
        b.ToTable("reservation_product_offers", "ops", table =>
        {
            table.HasCheckConstraint("ck_product_offer_revision", "revision > 0 AND selection_revision > 0");
            table.HasCheckConstraint("ck_product_offer_totals", "total >= 0 AND initial_included_total >= 0");
        });
        b.HasKey(row => row.Id);
        b.Property(row => row.Id).HasColumnName("id");
        b.Property(row => row.ReservationId).HasColumnName("reservation_id");
        b.Property(row => row.SelectionRevisionId).HasColumnName("selection_revision_id");
        b.Property(row => row.SelectionRevision).HasColumnName("selection_revision");
        b.Property(row => row.Revision).HasColumnName("revision");
        b.Property(row => row.RequestId).HasColumnName("request_id");
        b.Property(row => row.RequestHash).HasColumnName("request_hash").HasMaxLength(64).IsRequired();
        b.Property(row => row.TermsHash).HasColumnName("terms_hash").HasMaxLength(64).IsRequired();
        b.Property(row => row.ActorUserId).HasColumnName("actor_user_id");
        b.Property(row => row.CreatedAt).HasColumnName("created_at");
        b.Property(row => row.Total).HasColumnName("total").HasPrecision(28, 2);
        b.Property(row => row.InitialIncludedTotal).HasColumnName("initial_included_total").HasPrecision(28, 2);
        b.HasIndex(row => new { row.ReservationId, row.Revision }).IsUnique();
        b.HasIndex(row => new { row.ReservationId, row.RequestId }).IsUnique();
        b.HasOne(row => row.Reservation).WithMany().HasForeignKey(row => row.ReservationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(row => row.Selection).WithMany().HasForeignKey(row => row.SelectionRevisionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(row => row.ActorUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
