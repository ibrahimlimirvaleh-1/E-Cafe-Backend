using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class FeedbackEntryConfiguration : IEntityTypeConfiguration<FeedbackEntry>
{
    public void Configure(EntityTypeBuilder<FeedbackEntry> builder)
    {
        builder.ToTable("entries", "feedback", table =>
        {
            table.HasCheckConstraint("ck_feedback_entry_kind", """ "Kind" IN ('message','resolution','reopen') """);
            table.HasCheckConstraint("ck_feedback_author", """ "AuthorKind" IN ('customer','manager','support') """);
            table.HasCheckConstraint("ck_feedback_body", """ length(btrim("Body")) > 0 AND "Sequence" > 0 """);
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Body).HasColumnType("text").IsRequired();
        builder.Property(row => row.Kind).HasMaxLength(16).IsRequired();
        builder.Property(row => row.AuthorKind).HasMaxLength(16).IsRequired();
        builder.HasOne(row => row.Thread).WithMany(row => row.Entries).HasForeignKey(row => row.ThreadId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(row => row.ImageFile).WithMany(row => row.FeedbackEntries).HasForeignKey(row => row.ImageFileId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.ThreadId, row.Sequence }).IsUnique();
    }
}
