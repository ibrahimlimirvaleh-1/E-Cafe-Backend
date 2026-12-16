using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class CampaignEmailPreferenceConfiguration : IEntityTypeConfiguration<CampaignEmailPreference>
{
    public void Configure(EntityTypeBuilder<CampaignEmailPreference> builder)
    {
        builder.ToTable("campaign_email_preferences", "notification");
        builder.HasKey(row => row.UserId);
        builder.Property(row => row.Version).IsConcurrencyToken();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
