using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class RestaurantPackageVersionConfiguration : IEntityTypeConfiguration<RestaurantPackageVersion>
{
    public void Configure(EntityTypeBuilder<RestaurantPackageVersion> builder)
    {
        builder.ToTable("restaurant_package_versions", "core", table =>
        {
            table.HasCheckConstraint("ck_restaurant_package_versions_number", "version > 0");
            table.HasCheckConstraint("ck_restaurant_package_versions_modules", "modules BETWEEN 0 AND 7 AND (modules & 2 = 0 OR modules & 1 = 1)");
        });
        builder.HasKey(value => value.Id);
        builder.Property(value => value.Id).HasColumnName("id");
        builder.Property(value => value.PackageId).HasColumnName("package_id");
        builder.Property(value => value.Version).HasColumnName("version");
        builder.Property(value => value.Modules).HasColumnName("modules");
        builder.Property(value => value.MonthlyPrice).HasColumnName("monthly_price").HasPrecision(10, 2);
        builder.Property(value => value.PublishedAt).HasColumnName("published_at");
        builder.HasIndex(value => new { value.PackageId, value.Version }).IsUnique();
        builder.HasOne(value => value.Package).WithMany(value => value.Versions)
            .HasForeignKey(value => value.PackageId).OnDelete(DeleteBehavior.Restrict);
    }
}
