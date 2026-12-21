using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class RestaurantDiscoveryConfiguration : IEntityTypeConfiguration<RestaurantDiscovery>
{
    /// <summary>Restoranin omurluk bir elanini ve atomik fanout kursorunu saxlayir.</summary>
    public void Configure(EntityTypeBuilder<RestaurantDiscovery> builder)
    {
        builder.ToTable("restaurant_discoveries", "notification", table => table.HasCheckConstraint(
            "discovery_cursor_valid", "\"CursorUserId\" >= 0 AND \"AudienceMaxUserId\" >= \"CursorUserId\""));
        builder.HasKey(row => row.RestaurantId);
        builder.Property(row => row.RestaurantId).ValueGeneratedNever();
        builder.Property(row => row.RestaurantName).IsRequired();
        builder.HasIndex(row => new { row.CompletedAt, row.RestaurantId });
        builder.HasOne<Restaurant>().WithMany().HasForeignKey(row => row.RestaurantId).OnDelete(DeleteBehavior.Restrict);
    }
}
