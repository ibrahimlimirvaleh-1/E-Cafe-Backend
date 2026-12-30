using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRestaurantPackageCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "floor_plan_included",
                schema: "core",
                table: "restaurant_contracts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "package_activated_at",
                schema: "core",
                table: "restaurant_contracts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "package_name_snapshot",
                schema: "core",
                table: "restaurant_contracts",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "package_terminated_at",
                schema: "core",
                table: "restaurant_contracts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "package_version_id",
                schema: "core",
                table: "restaurant_contracts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "panorama_agreed",
                schema: "core",
                table: "restaurant_contracts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "replaces_contract_id",
                schema: "core",
                table: "restaurant_contracts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "superseded_at",
                schema: "core",
                table: "restaurant_contracts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "restaurant_packages",
                schema: "core",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    internal_description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    is_coming_soon = table.Column<bool>(type: "boolean", nullable: false),
                    is_archived = table.Column<bool>(type: "boolean", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    current_version_number = table.Column<int>(type: "integer", nullable: false),
                    draft_modules = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_restaurant_packages", x => x.id);
                    table.CheckConstraint("ck_restaurant_packages_coming_soon", "NOT is_coming_soon OR current_version_number = 0");
                    table.CheckConstraint("ck_restaurant_packages_draft_modules", "draft_modules BETWEEN 0 AND 7 AND (draft_modules & 2 = 0 OR draft_modules & 1 = 1)");
                    table.CheckConstraint("ck_restaurant_packages_revision", "revision > 0 AND current_version_number >= 0");
                });

            migrationBuilder.CreateTable(
                name: "restaurant_package_versions",
                schema: "core",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    package_id = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    modules = table.Column<int>(type: "integer", nullable: false),
                    published_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_restaurant_package_versions", x => x.id);
                    table.CheckConstraint("ck_restaurant_package_versions_modules", "modules BETWEEN 0 AND 7 AND (modules & 2 = 0 OR modules & 1 = 1)");
                    table.CheckConstraint("ck_restaurant_package_versions_number", "version > 0");
                    table.ForeignKey(
                        name: "FK_restaurant_package_versions_restaurant_packages_package_id",
                        column: x => x.package_id,
                        principalSchema: "core",
                        principalTable: "restaurant_packages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_restaurant_contracts_package_version_id",
                schema: "core",
                table: "restaurant_contracts",
                column: "package_version_id");

            migrationBuilder.CreateIndex(
                name: "IX_restaurant_package_versions_package_id_version",
                schema: "core",
                table: "restaurant_package_versions",
                columns: new[] { "package_id", "version" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_restaurant_contracts_restaurant_package_versions_package_ve~",
                schema: "core",
                table: "restaurant_contracts",
                column: "package_version_id",
                principalSchema: "core",
                principalTable: "restaurant_package_versions",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM core.restaurant_packages) OR
                       EXISTS (SELECT 1 FROM core.restaurant_contracts WHERE package_version_id IS NOT NULL OR superseded_at IS NOT NULL)
                    THEN
                        RAISE EXCEPTION 'Package catalog or contract history exists; back up and migrate it before rollback.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_restaurant_contracts_restaurant_package_versions_package_ve~",
                schema: "core",
                table: "restaurant_contracts");

            migrationBuilder.DropTable(
                name: "restaurant_package_versions",
                schema: "core");

            migrationBuilder.DropTable(
                name: "restaurant_packages",
                schema: "core");

            migrationBuilder.DropIndex(
                name: "IX_restaurant_contracts_package_version_id",
                schema: "core",
                table: "restaurant_contracts");

            migrationBuilder.DropColumn(
                name: "floor_plan_included",
                schema: "core",
                table: "restaurant_contracts");

            migrationBuilder.DropColumn(
                name: "package_activated_at",
                schema: "core",
                table: "restaurant_contracts");

            migrationBuilder.DropColumn(
                name: "package_name_snapshot",
                schema: "core",
                table: "restaurant_contracts");

            migrationBuilder.DropColumn(
                name: "package_terminated_at",
                schema: "core",
                table: "restaurant_contracts");

            migrationBuilder.DropColumn(
                name: "package_version_id",
                schema: "core",
                table: "restaurant_contracts");

            migrationBuilder.DropColumn(
                name: "panorama_agreed",
                schema: "core",
                table: "restaurant_contracts");

            migrationBuilder.DropColumn(
                name: "replaces_contract_id",
                schema: "core",
                table: "restaurant_contracts");

            migrationBuilder.DropColumn(
                name: "superseded_at",
                schema: "core",
                table: "restaurant_contracts");
        }
    }
}
