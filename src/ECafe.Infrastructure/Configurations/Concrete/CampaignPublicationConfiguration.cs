using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class CampaignPublicationConfiguration : IEntityTypeConfiguration<CampaignPublication>
{
    public void Configure(EntityTypeBuilder<CampaignPublication> builder)
    {
        builder.ToTable("campaign_publications", "notification", table =>
        {
            table.HasCheckConstraint("publication_version_positive", "\"CampaignVersion\" > 0");
            table.HasCheckConstraint("publication_cursor_valid", "\"CursorUserId\" >= 0 AND \"AudienceMaxUserId\" >= \"CursorUserId\"");
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.SnapshotJson).HasColumnType("jsonb").IsRequired();
        builder.HasIndex(row => new { row.CampaignId, row.CampaignVersion }).IsUnique();
        builder.HasIndex(row => new { row.CompletedAt, row.Id });
        builder.HasOne(row => row.Campaign).WithMany().HasForeignKey(row => row.CampaignId).OnDelete(DeleteBehavior.Restrict);
    }
}
