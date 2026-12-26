using ECafe.Domain.Constants;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete
{
    public class RestaurantConfiguration : DbEntityConfig<Restaurant>
    {
        public override void Configure(EntityTypeBuilder<Restaurant> builder)
        {
            builder.HasKey(e => e.Id).HasName("restaurants_pkey");

            builder.ToTable("restaurants", "core", t =>
            {
                t.HasCheckConstraint(
                    "ck_restaurants_latitude_range",
                    "latitude IS NULL OR (latitude >= -90 AND latitude <= 90)");
                t.HasCheckConstraint(
                    "ck_restaurants_longitude_range",
                    "longitude IS NULL OR (longitude >= -180 AND longitude <= 180)");
            });

            builder.Property(e => e.Id).HasColumnName("id");
            builder.Property(e => e.ReportDayStartHour).HasColumnName("report_day_start_hour").HasDefaultValue(0);
            builder.Property(e => e.ReportDayVersion).HasColumnName("report_day_version").HasDefaultValue(1L).IsConcurrencyToken();
            builder.ToTable("restaurants", "core", t => t.HasCheckConstraint("ck_restaurants_report_day", "report_day_start_hour BETWEEN 0 AND 12 AND report_day_version > 0"));
            builder.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            builder.Property(e => e.MobilePushEnabled)
                .HasDefaultValue(false)
                .HasColumnName("mobile_push_enabled");
            builder.Property(e => e.ShowMobileDownloadLink)
                .HasDefaultValue(false)
                .HasColumnName("show_mobile_download_link");
            builder.Property(e => e.ReservationPreselectionEnabled)
                .HasDefaultValue(false)
                .HasColumnName("reservation_preselection_enabled");
            builder.Property(e => e.TablePanoramaVersion).HasDefaultValue(1).IsConcurrencyToken().HasColumnName("table_panorama_version");
            builder.Property(e => e.TablePanoramaEnabled)
                .HasDefaultValue(false)
                .HasColumnName("table_panorama_enabled");
            builder.Property(e => e.ReservationPreselectionVersion)
                .HasDefaultValue(1L)
                .IsConcurrencyToken()
                .HasColumnName("reservation_preselection_version");
            builder.Property(e => e.Location)
                .HasMaxLength(200)
                .HasColumnName("location");
            builder.Property(e => e.Latitude)
                .HasColumnName("latitude");
            builder.Property(e => e.Longitude)
                .HasColumnName("longitude");
            builder.Property(e => e.PlaceId)
                .HasMaxLength(150)
                .HasColumnName("place_id");
            builder.Property(e => e.Name)
                .HasMaxLength(50)
                .HasColumnName("name");
            builder.Property(e => e.Phone)
                .HasMaxLength(50)
                .HasColumnName("phone");
            builder.Property(e => e.RestaurantGroupId)
                .HasColumnName("restaurant_group_id");
            builder.Property(e => e.BranchName)
                .HasMaxLength(100)
                .HasColumnName("branch_name");
            builder.Property(e => e.RatingAverage)
                .HasPrecision(3, 2)
                .HasColumnName("rating_average");
            builder.Property(e => e.RatingCount)
                .HasDefaultValue(0)
                .HasColumnName("rating_count");
            builder.Property(e => e.CancellationWindowMinutes)
                .HasDefaultValue(60)
                .HasColumnName("cancellation_window_minutes");
            builder.Property(e => e.ReservationPreBlockMinutes)
                .HasDefaultValue(60)
                .HasColumnName("reservation_pre_block_minutes");
            builder.Property(e => e.TableTurnoverBufferMinutes)
                .HasDefaultValue(15)
                .HasColumnName("table_turnover_buffer_minutes");
            builder.Property(e => e.NoShowGraceMinutes)
                .HasDefaultValue(15)
                .HasColumnName("no_show_grace_minutes");
            builder.Property(e => e.PaymentHoldMinutes)
                .HasDefaultValue(15)
                .HasColumnName("payment_hold_minutes");
            builder.Property(e => e.RestaurantResponseMinutes)
                .HasDefaultValue(15)
                .HasColumnName("restaurant_response_minutes");
            builder.Property(e => e.ServiceFeePercent)
                .HasPrecision(5, 2)
                .HasDefaultValue(0m)
                .HasColumnName("service_fee_percent");

            builder.Property(e => e.StaffSettlementPeriod)
                .HasDefaultValue((int)StaffSettlementPeriod.Weekly)
                .HasColumnName("staff_settlement_period");

            builder.Property(e => e.TimeZone)
                .HasMaxLength(64)
                .HasDefaultValue(RestaurantDefaults.TimeZone)
                .HasColumnName("time_zone");

            builder.HasOne(e => e.RestaurantGroup)
                .WithMany(e => e.Restaurants)
                .HasForeignKey(e => e.RestaurantGroupId)
                .HasConstraintName("restaurants_restaurant_group_id_fkey");
        }
    }
}
