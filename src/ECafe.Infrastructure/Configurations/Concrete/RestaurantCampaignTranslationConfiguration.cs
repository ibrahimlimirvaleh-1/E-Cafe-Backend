using ECafe.Domain.Entities;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class RestaurantCampaignTranslationConfiguration : IEntityTypeConfiguration<RestaurantCampaignTranslation>
{
    /// <summary>Kampaniya və dilə aid kompozit açarı, mətn hədlərini və real FK-ları mövcud tərcümə modeli ilə uyğun qurur.</summary>
    public void Configure(EntityTypeBuilder<RestaurantCampaignTranslation> builder)
    {
        builder.HasBaseType((Type?)null);
        builder.ToTable("restaurant_campaign_translations", "core");
        builder.HasKey(row => new { row.RestaurantCampaignId, row.LanguageId });
        builder.Property(row => row.Title).HasMaxLength(RestaurantCampaignPolicy.MaximumTitleLength);
        builder.Property(row => row.Body).HasMaxLength(RestaurantCampaignPolicy.MaximumBodyLength);
        builder.Property(row => row.Revision).IsConcurrencyToken();
        builder.HasOne(row => row.RestaurantCampaign).WithMany(row => row.Translations)
            .HasForeignKey(row => row.RestaurantCampaignId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(row => row.Language).WithMany().HasForeignKey(row => row.LanguageId).OnDelete(DeleteBehavior.Restrict);
        builder.HasQueryFilter(row => !row.RestaurantCampaign.Restaurant.IsDeleted);
    }
}
