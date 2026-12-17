using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete
{
    public class ReviewConfiguration
    : IEntityTypeConfiguration<Review>
    {
        /// <summary>Əvvəlki rəyləri qoruyur; dəqiq numeric qiymətdə 0.1 addımını və ziyarət üzrə bir aktiv rəyi tələb edir.</summary>
        public void Configure(EntityTypeBuilder<Review> builder)
        {
            builder.ToTable("reviews", "review", table =>
            {
                table.HasCheckConstraint("review_rating_range", "\"TableSessionId\" IS NULL OR \"Rating\" BETWEEN 1 AND 5");
                table.HasCheckConstraint("review_rating_increment", "\"Rating\" = trunc(\"Rating\", 1)");
            });

            builder.HasKey(x => x.Id);

            builder.Property(x => x.Rating).HasColumnType("numeric");

            builder.Property(x => x.Comment)
                .HasMaxLength(1000);


            builder.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(x => x.Restaurant)
                .WithMany()
                .HasForeignKey(x => x.RestaurantId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(x => x.VisitState).WithMany(x => x.Reviews).HasForeignKey(x => x.TableSessionId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasIndex(x => x.TableSessionId).IsUnique()
                .HasFilter("\"TableSessionId\" IS NOT NULL AND \"IsDeleted\" = FALSE");
            builder.HasIndex(x => new { x.RestaurantId, x.Id });
        }
    }
}
