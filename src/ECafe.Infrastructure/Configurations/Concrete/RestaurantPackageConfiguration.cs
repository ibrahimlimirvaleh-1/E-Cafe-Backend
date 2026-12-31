using ECafe.Domain.Entities;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class RestaurantPackageConfiguration : IEntityTypeConfiguration<RestaurantPackage>
{
    public void Configure(EntityTypeBuilder<RestaurantPackage> builder)
    {
        builder.ToTable("restaurant_packages", "core", table =>
        {
            table.HasCheckConstraint("ck_restaurant_packages_revision", "revision > 0 AND current_version_number >= 0");
            table.HasCheckConstraint("ck_restaurant_packages_draft_modules", "draft_modules BETWEEN 0 AND 7 AND (draft_modules & 2 = 0 OR draft_modules & 1 = 1)");
            table.HasCheckConstraint("ck_restaurant_packages_coming_soon", "NOT is_coming_soon OR current_version_number = 0");
        });
        builder.HasKey(value => value.Id);
        builder.Property(value => value.Id).HasColumnName("id");
        builder.Property(value => value.Name).HasColumnName("name").HasMaxLength(PackageModulePolicy.NameMaxLength).IsRequired();
        builder.Property(value => value.InternalDescription).HasColumnName("internal_description").HasMaxLength(PackageModulePolicy.DescriptionMaxLength);
        builder.Property(value => value.IsComingSoon).HasColumnName("is_coming_soon");
        builder.Property(value => value.IsArchived).HasColumnName("is_archived");
        builder.Property(value => value.Revision).HasColumnName("revision").IsConcurrencyToken();
        builder.Property(value => value.CurrentVersionNumber).HasColumnName("current_version_number");
        builder.Property(value => value.DraftModules).HasColumnName("draft_modules");
        builder.Property(value => value.DraftMonthlyPrice).HasColumnName("draft_monthly_price").HasPrecision(10, 2);
    }
}
