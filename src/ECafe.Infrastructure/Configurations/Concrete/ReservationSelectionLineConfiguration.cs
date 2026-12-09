using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class ReservationSelectionLineConfiguration : IEntityTypeConfiguration<ReservationSelectionLine>
{
    public void Configure(EntityTypeBuilder<ReservationSelectionLine> builder)
    {
        builder.ToTable("reservation_selection_lines", "ops", table =>
        {
            table.HasCheckConstraint("ck_selection_quantity_positive", "quantity > 0");
            table.HasCheckConstraint("ck_selection_price_nonnegative", "initial_unit_price >= 0");
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("id");
        builder.Property(row => row.RevisionId).HasColumnName("revision_id");
        builder.Property(row => row.ItemId).HasColumnName("item_id");
        builder.Property(row => row.Name).HasColumnName("name").HasMaxLength(150).IsRequired();
        builder.Property(row => row.InitialUnitPrice).HasColumnName("initial_unit_price").HasPrecision(10, 2);
        builder.Property(row => row.Quantity).HasColumnName("quantity");
        builder.Property(row => row.Note).HasColumnName("note").HasMaxLength(500);
        builder.HasIndex(row => new { row.RevisionId, row.ItemId }).IsUnique();
        builder.HasOne(row => row.Revision).WithMany(row => row.Lines)
            .HasForeignKey(row => row.RevisionId).OnDelete(DeleteBehavior.Restrict);
        // Snapshot keeps its identity even after a catalog item is removed.
    }
}
