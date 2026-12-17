using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class ReviewReportConfiguration : IEntityTypeConfiguration<ReviewReport>
{
    /// <summary>Şikayəti moderasiya qərarı etmədən saxlayır; yalnız platformanın qorunan baxışına verilir.</summary>
    public void Configure(EntityTypeBuilder<ReviewReport> builder)
    {
        builder.ToTable("review_reports", "review");
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Reason).IsRequired();
        builder.HasIndex(row => new { row.ReviewId, row.Id });
        builder.HasOne(row => row.Review).WithMany().HasForeignKey(row => row.ReviewId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ReportedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
