using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class ReservationSelectionRevisionConfiguration : IEntityTypeConfiguration<ReservationSelectionRevision>
{
    public void Configure(EntityTypeBuilder<ReservationSelectionRevision> builder)
    {
        builder.ToTable("reservation_selection_revisions", "ops", table =>
            table.HasCheckConstraint("ck_selection_revision_positive", "revision > 0"));
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("id");
        builder.Property(row => row.ReservationId).HasColumnName("reservation_id");
        builder.Property(row => row.Revision).HasColumnName("revision");
        builder.Property(row => row.RequestId).HasColumnName("request_id");
        builder.Property(row => row.RequestHash).HasColumnName("request_hash").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ActorUserId).HasColumnName("actor_user_id");
        builder.Property(row => row.ChangedAt).HasColumnName("changed_at");
        builder.HasIndex(row => new { row.ReservationId, row.Revision }).IsUnique();
        builder.HasIndex(row => new { row.ReservationId, row.RequestId }).IsUnique();
        builder.HasOne(row => row.Reservation).WithMany(row => row.SelectionRevisions)
            .HasForeignKey(row => row.ReservationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ActorUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
