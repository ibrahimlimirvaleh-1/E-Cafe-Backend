using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class AudienceEmailDeliveryConfiguration : IEntityTypeConfiguration<AudienceEmailDelivery>
{
    /// <summary>Her inbox bildirisinin tek email niyyetini ve worker lease-ini saxlayir.</summary>
    public void Configure(EntityTypeBuilder<AudienceEmailDelivery> builder)
    {
        builder.ToTable("audience_email_deliveries", "notification");
        builder.HasKey(row => row.NotificationId);
        builder.Property(row => row.Kind).HasMaxLength(32).IsRequired();
        builder.Property(row => row.ErrorCode).HasMaxLength(64);
        builder.Property(row => row.LeaseId).IsConcurrencyToken();
        builder.HasOne(row => row.Notification).WithOne().HasForeignKey<AudienceEmailDelivery>(row => row.NotificationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.CompletedAt, row.NextAttemptAt, row.LockedUntil });
    }
}
