using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class FeedbackThreadConfiguration : IEntityTypeConfiguration<FeedbackThread>
{
    public void Configure(EntityTypeBuilder<FeedbackThread> builder)
    {
        builder.ToTable("threads", "feedback", table =>
        {
            table.HasCheckConstraint("ck_feedback_destination", """("Destination" = 'support' AND "RestaurantId" IS NULL) OR ("Destination" = 'restaurant' AND "RestaurantId" IS NOT NULL)""");
            table.HasCheckConstraint("ck_feedback_status", """ "Status" IN ('new','active','resolved') """);
            table.HasCheckConstraint("ck_feedback_record", """ "ReservationId" IS NULL OR "OrderId" IS NULL """);
            table.HasCheckConstraint("ck_feedback_version", """ "Version" > 0 AND "LastSequence" > 0 """);
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Destination).HasMaxLength(16).IsRequired();
        builder.Property(row => row.Status).HasMaxLength(16).IsRequired();
        builder.Property(row => row.Version).IsConcurrencyToken();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.CustomerUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(row => row.Restaurant).WithMany().HasForeignKey(row => row.RestaurantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Reservation>().WithMany().HasForeignKey(row => row.ReservationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Order>().WithMany().HasForeignKey(row => row.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.CustomerUserId, row.UpdatedAtUtc, row.Id });
        builder.HasIndex(row => new { row.Destination, row.RestaurantId, row.UpdatedAtUtc, row.Id });
    }
}
