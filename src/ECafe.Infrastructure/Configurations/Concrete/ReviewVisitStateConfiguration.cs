using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class ReviewVisitStateConfiguration : IEntityTypeConfiguration<ReviewVisitState>
{
    /// <summary>Moderasiya və versiyanı silinən rəydən ayırıb ziyarətin ömrü boyu saxlayır.</summary>
    public void Configure(EntityTypeBuilder<ReviewVisitState> builder)
    {
        builder.ToTable("review_visits", "review", table => table.HasCheckConstraint("review_visit_version", "\"Version\" > 0"));
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.Version).IsConcurrencyToken();
        builder.HasOne(row => row.Session).WithOne().HasForeignKey<ReviewVisitState>(row => row.Id).OnDelete(DeleteBehavior.Restrict);
    }
}
