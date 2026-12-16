using ECafe.Domain.Entities;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class SiteHolidaySettingConfiguration : IEntityTypeConfiguration<SiteHolidaySetting>
{
    public void Configure(EntityTypeBuilder<SiteHolidaySetting> builder)
    {
        builder.ToTable("site_holiday_settings", "platform", table =>
        {
            table.HasCheckConstraint("site_holiday_singleton", "\"Id\" = 1");
            table.HasCheckConstraint("site_holiday_revision_positive", "\"Revision\" > 0");
            table.HasCheckConstraint("site_holiday_enabled_preset", "NOT \"Enabled\" OR \"PresetKey\" IS NOT NULL");
            table.HasCheckConstraint("site_holiday_known_preset", "\"PresetKey\" IS NULL OR \"PresetKey\" IN (" +
                string.Join(",", SiteHolidayPolicy.PresetKeys.Select(key => "'" + key + "'")) + ")");
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.PresetKey).HasMaxLength(40);
        builder.Property(row => row.Revision).IsConcurrencyToken();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.UpdatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
