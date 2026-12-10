using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class ReservationProductOfferLineConfiguration : IEntityTypeConfiguration<ReservationProductOfferLine>
{
    public void Configure(EntityTypeBuilder<ReservationProductOfferLine> b)
    {
        b.ToTable("reservation_product_offer_lines", "ops", table =>
        {
            table.HasCheckConstraint("ck_product_offer_line_quantity", "item_id > 0 AND quantity > 0");
            table.HasCheckConstraint("ck_product_offer_line_price", "initial_unit_price >= 0 AND (current_unit_price IS NULL OR current_unit_price >= 0)");
            table.HasCheckConstraint("ck_product_offer_line_included", "NOT included OR (availability = 'available' AND NOT excluded_by_customer AND current_unit_price IS NOT NULL AND current_name IS NOT NULL)");
            table.HasCheckConstraint("ck_product_offer_availability", "availability IN ('available', 'unavailable', 'notOnSale')");
        });
        b.HasKey(row => row.Id);
        b.Property(row => row.Id).HasColumnName("id");
        b.Property(row => row.OfferId).HasColumnName("offer_id");
        b.Property(row => row.ItemId).HasColumnName("item_id");
        b.Property(row => row.Name).HasColumnName("name").HasMaxLength(150).IsRequired();
        b.Property(row => row.CurrentName).HasColumnName("current_name").HasMaxLength(150);
        b.Property(row => row.Quantity).HasColumnName("quantity");
        b.Property(row => row.Note).HasColumnName("note").HasMaxLength(500);
        b.Property(row => row.InitialUnitPrice).HasColumnName("initial_unit_price").HasPrecision(10, 2);
        b.Property(row => row.CurrentUnitPrice).HasColumnName("current_unit_price").HasPrecision(10, 2);
        b.Property(row => row.Availability).HasColumnName("availability").HasMaxLength(16).IsRequired();
        b.Property(row => row.ExcludedByCustomer).HasColumnName("excluded_by_customer");
        b.Property(row => row.Included).HasColumnName("included");
        b.Property(row => row.CatalogVersion).HasColumnName("catalog_version").HasMaxLength(64).IsRequired();
        b.HasIndex(row => new { row.OfferId, row.ItemId }).IsUnique();
        b.HasOne(row => row.Offer).WithMany(row => row.Lines).HasForeignKey(row => row.OfferId).OnDelete(DeleteBehavior.Restrict);
    }
}
