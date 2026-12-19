using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class ProductAnnouncementRoleConfiguration : IEntityTypeConfiguration<ProductAnnouncementRole>
{
    public void Configure(EntityTypeBuilder<ProductAnnouncementRole> builder)
    {
        builder.ToTable("product_announcement_roles", "platform");
        builder.HasKey(value => new { value.AnnouncementId, value.RoleId });
        builder.HasIndex(value => new { value.RoleId, value.AnnouncementId });
        builder.HasOne<Role>().WithMany().HasForeignKey(value => value.RoleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasData(new ProductAnnouncementRole { AnnouncementId = 1, RoleId = (int)RoleCode.Customer });
    }
}
