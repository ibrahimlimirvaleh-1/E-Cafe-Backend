using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class CampaignBroadcastRecipientConfiguration : IEntityTypeConfiguration<CampaignBroadcastRecipient>
{
    public void Configure(EntityTypeBuilder<CampaignBroadcastRecipient> builder)
    {
        builder.ToTable("campaign_broadcast_recipients", "notification");
        builder.HasKey(row => new { row.PublicationId, row.UserId });
        builder.Property(row => row.Language).HasMaxLength(2);
        builder.Property(row => row.EmailErrorCode).HasMaxLength(40);
        builder.Property(row => row.EmailLeaseId).IsConcurrencyToken();
        builder.HasOne(row => row.Publication).WithMany().HasForeignKey(row => row.PublicationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(row => row.User).WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(row => row.Notification).WithMany().HasForeignKey(row => row.NotificationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => row.NotificationId).IsUnique();
        builder.HasIndex(row => new { row.EmailCompletedAt, row.EmailNextAttemptAt, row.EmailLockedUntil });
    }
}
