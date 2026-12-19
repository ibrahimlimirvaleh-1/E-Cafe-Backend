using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class ProductAnnouncementReceiptConfiguration : IEntityTypeConfiguration<ProductAnnouncementReceipt>
{
    public void Configure(EntityTypeBuilder<ProductAnnouncementReceipt> builder)
    {
        builder.ToTable("product_announcement_receipts", "platform");
        builder.HasKey(value => new { value.UserId, value.RoleId, value.AnnouncementId, value.Version });
        builder.HasOne<ProductAnnouncement>().WithMany().HasForeignKey(value => value.AnnouncementId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<User>().WithMany().HasForeignKey(value => value.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Role>().WithMany().HasForeignKey(value => value.RoleId).OnDelete(DeleteBehavior.Restrict);
    }
}
