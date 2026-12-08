using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReservationPreselectionSetting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "reservation_preselection_enabled",
                schema: "core",
                table: "restaurants",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "reservation_preselection_version",
                schema: "core",
                table: "restaurants",
                type: "bigint",
                nullable: false,
                defaultValue: 1L);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "reservation_preselection_enabled",
                schema: "core",
                table: "restaurants");

            migrationBuilder.DropColumn(
                name: "reservation_preselection_version",
                schema: "core",
                table: "restaurants");
        }
    }
}
