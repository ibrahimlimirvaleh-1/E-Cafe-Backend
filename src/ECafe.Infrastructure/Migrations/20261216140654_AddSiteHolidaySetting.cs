using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSiteHolidaySetting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "site_holiday_settings",
                schema: "platform",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    PresetKey = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_site_holiday_settings", x => x.Id);
                    table.CheckConstraint("site_holiday_enabled_preset", "NOT \"Enabled\" OR \"PresetKey\" IS NOT NULL");
                    table.CheckConstraint("site_holiday_known_preset", "\"PresetKey\" IS NULL OR \"PresetKey\" IN ('newyear','novruz','ramazan','qurban','womens_day','victory_may','independence','national_salvation','armed_forces','sovereignty','independence_restoration','victory_november','flag_day','constitution','national_revival','solidarity')");
                    table.CheckConstraint("site_holiday_revision_positive", "\"Revision\" > 0");
                    table.CheckConstraint("site_holiday_singleton", "\"Id\" = 1");
                    table.ForeignKey(
                        name: "FK_site_holiday_settings_users_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_site_holiday_settings_UpdatedByUserId",
                schema: "platform",
                table: "site_holiday_settings",
                column: "UpdatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "site_holiday_settings",
                schema: "platform");
        }
    }
}
