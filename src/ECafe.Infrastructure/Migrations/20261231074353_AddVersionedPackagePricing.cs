using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddVersionedPackagePricing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "draft_monthly_price",
                schema: "core",
                table: "restaurant_packages",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "monthly_price",
                schema: "core",
                table: "restaurant_package_versions",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "package_fee",
                schema: "core",
                table: "restaurant_contracts",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "panorama_capture_fee",
                schema: "core",
                table: "restaurant_contracts",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM core.restaurant_packages WHERE draft_monthly_price IS NOT NULL)
                        OR EXISTS (SELECT 1 FROM core.restaurant_package_versions WHERE monthly_price IS NOT NULL)
                        OR EXISTS (SELECT 1 FROM core.restaurant_contracts WHERE package_fee IS NOT NULL OR panorama_capture_fee IS NOT NULL)
                    THEN
                        RAISE EXCEPTION 'Cannot remove package pricing while records contain pricing data.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropColumn(
                name: "draft_monthly_price",
                schema: "core",
                table: "restaurant_packages");

            migrationBuilder.DropColumn(
                name: "monthly_price",
                schema: "core",
                table: "restaurant_package_versions");

            migrationBuilder.DropColumn(
                name: "package_fee",
                schema: "core",
                table: "restaurant_contracts");

            migrationBuilder.DropColumn(
                name: "panorama_capture_fee",
                schema: "core",
                table: "restaurant_contracts");
        }
    }
}
