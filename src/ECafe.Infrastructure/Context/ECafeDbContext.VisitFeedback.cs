using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Context;

public partial class ECafeDbContext
{
    /// <summary>Yeni rəy növləri üçün #146-dan ayrı hədəf, görünüş və əməliyyat qeydlərini konfiqurasiya edir.</summary>
    private static void ConfigureVisitFeedback(ModelBuilder modelBuilder)
    {
        var targets = modelBuilder.Entity<VisitFeedbackTarget>();
        targets.ToTable("visit_feedback_targets", "review", table =>
            table.HasCheckConstraint("visit_feedback_target_version_nonnegative", "\"Version\" >= 0"));
        targets.HasIndex(row => row.VisitId).IsUnique().HasFilter("\"ItemId\" IS NULL");
        targets.HasIndex(row => new { row.VisitId, row.ItemId }).IsUnique().HasFilter("\"ItemId\" IS NOT NULL");
        targets.HasOne(row => row.Visit).WithMany().HasForeignKey(row => row.VisitId).OnDelete(DeleteBehavior.Restrict);
        targets.HasOne(row => row.Item).WithMany().HasForeignKey(row => row.ItemId).OnDelete(DeleteBehavior.Restrict);

        var reviews = modelBuilder.Entity<VisitFeedback>();
        reviews.ToTable("visit_feedback_reviews", "review", table =>
        {
            table.HasCheckConstraint("visit_feedback_rating_range", "\"Rating\" BETWEEN 1 AND 5");
            table.HasCheckConstraint("visit_feedback_reply_pair", "(\"ReplyBody\" IS NULL) = (\"RepliedAt\" IS NULL)");
        });
        reviews.Property(row => row.Rating).HasColumnType("numeric");
        reviews.Property(row => row.Comment).HasMaxLength(1000);
        reviews.Property(row => row.ReplyBody).HasMaxLength(1000);
        reviews.HasIndex(row => row.TargetId).IsUnique().HasFilter("\"IsDeleted\" = FALSE");
        reviews.HasOne(row => row.Target).WithMany(row => row.Reviews).HasForeignKey(row => row.TargetId).OnDelete(DeleteBehavior.Restrict);
        reviews.HasOne(row => row.User).WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Restrict);

        var reactions = modelBuilder.Entity<VisitFeedbackReaction>();
        reactions.ToTable("visit_feedback_reactions", "review");
        reactions.HasKey(row => new { row.ReviewId, row.UserId });
        reactions.HasOne(row => row.Review).WithMany(row => row.Reactions).HasForeignKey(row => row.ReviewId).OnDelete(DeleteBehavior.Restrict);
        reactions.HasOne<User>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Restrict);

        var reports = modelBuilder.Entity<VisitFeedbackReport>();
        reports.ToTable("visit_feedback_reports", "review");
        reports.Property(row => row.Reason).HasMaxLength(1000);
        reports.HasOne(row => row.Review).WithMany(row => row.Reports).HasForeignKey(row => row.ReviewId).OnDelete(DeleteBehavior.Restrict);
        reports.HasOne<User>().WithMany().HasForeignKey(row => row.ReportedByUserId).OnDelete(DeleteBehavior.Restrict);

        var operations = modelBuilder.Entity<VisitFeedbackOperation>();
        operations.ToTable("visit_feedback_operations", "review");
        operations.HasKey(row => new { row.UserId, row.RequestId });
        operations.Property(row => row.Audience).HasMaxLength(16);
        operations.Property(row => row.Kind).HasMaxLength(16);
        operations.Property(row => row.Fingerprint).HasMaxLength(64);
        operations.HasOne<User>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Restrict);
        operations.HasOne<Restaurant>().WithMany().HasForeignKey(row => row.RestaurantId).OnDelete(DeleteBehavior.Restrict);
        operations.HasOne<VisitFeedback>().WithMany().HasForeignKey(row => row.ReviewId).OnDelete(DeleteBehavior.Restrict);
        operations.HasOne<VisitFeedbackTarget>().WithMany().HasForeignKey(row => row.TargetId).OnDelete(DeleteBehavior.Restrict);
    }
}
