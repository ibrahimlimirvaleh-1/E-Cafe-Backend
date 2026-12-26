using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRestaurantReportDay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "report_day_start_hour",
                schema: "core",
                table: "restaurants",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "report_day_version",
                schema: "core",
                table: "restaurants",
                type: "bigint",
                nullable: false,
                defaultValue: 1L);

            migrationBuilder.AddCheckConstraint(
                name: "ck_restaurants_report_day",
                schema: "core",
                table: "restaurants",
                sql: "report_day_start_hour BETWEEN 0 AND 12 AND report_day_version > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM core.restaurants WHERE report_day_start_hour <> 0 OR report_day_version <> 1)
                    THEN RAISE EXCEPTION 'Cannot remove saved restaurant report-day settings'; END IF;
                END $$;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "ck_restaurants_report_day",
                schema: "core",
                table: "restaurants");

            migrationBuilder.DropColumn(
                name: "report_day_start_hour",
                schema: "core",
                table: "restaurants");

            migrationBuilder.DropColumn(
                name: "report_day_version",
                schema: "core",
                table: "restaurants");
        }
    }
}
