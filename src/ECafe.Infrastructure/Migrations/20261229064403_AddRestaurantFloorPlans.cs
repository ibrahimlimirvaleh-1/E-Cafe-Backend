using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRestaurantFloorPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "floor_plan_operations",
                schema: "ops",
                columns: table => new
                {
                    actor_user_id = table.Column<int>(type: "integer", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    restaurant_id = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    has_plan = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_floor_plan_operations", x => new { x.actor_user_id, x.request_id });
                });

            migrationBuilder.CreateTable(
                name: "restaurant_floor_plans",
                schema: "ops",
                columns: table => new
                {
                    restaurant_id = table.Column<int>(type: "integer", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_restaurant_floor_plans", x => x.restaurant_id);
                    table.CheckConstraint("ck_floor_plan_version", "version > 0");
                    table.ForeignKey(
                        name: "FK_restaurant_floor_plans_restaurants_restaurant_id",
                        column: x => x.restaurant_id,
                        principalSchema: "core",
                        principalTable: "restaurants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "floor_plan_images",
                schema: "ops",
                columns: table => new
                {
                    restaurant_id = table.Column<int>(type: "integer", nullable: false),
                    raster = table.Column<byte[]>(type: "bytea", nullable: false),
                    content_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    width = table.Column<int>(type: "integer", nullable: false),
                    height = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_floor_plan_images", x => x.restaurant_id);
                    table.CheckConstraint("ck_floor_plan_image_dimensions", "width > 0 AND height > 0");
                    table.CheckConstraint("ck_floor_plan_image_mime", "content_type IN ('image/jpeg', 'image/png', 'image/webp')");
                    table.CheckConstraint("ck_floor_plan_image_raster", "octet_length(raster) > 0 AND octet_length(raster) <= 10485760");
                    table.ForeignKey(
                        name: "FK_floor_plan_images_restaurant_floor_plans_restaurant_id",
                        column: x => x.restaurant_id,
                        principalSchema: "ops",
                        principalTable: "restaurant_floor_plans",
                        principalColumn: "restaurant_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "floor_plan_markers",
                schema: "ops",
                columns: table => new
                {
                    restaurant_id = table.Column<int>(type: "integer", nullable: false),
                    table_id = table.Column<int>(type: "integer", nullable: false),
                    x = table.Column<decimal>(type: "numeric(7,6)", precision: 7, scale: 6, nullable: false),
                    y = table.Column<decimal>(type: "numeric(7,6)", precision: 7, scale: 6, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_floor_plan_markers", x => new { x.restaurant_id, x.table_id });
                    table.CheckConstraint("ck_floor_plan_marker_coordinates", "x BETWEEN 0 AND 1 AND y BETWEEN 0 AND 1");
                    table.ForeignKey(
                        name: "FK_floor_plan_markers_restaurant_floor_plans_restaurant_id",
                        column: x => x.restaurant_id,
                        principalSchema: "ops",
                        principalTable: "restaurant_floor_plans",
                        principalColumn: "restaurant_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_floor_plan_markers_tables_table_id",
                        column: x => x.table_id,
                        principalSchema: "ops",
                        principalTable: "tables",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_floor_plan_markers_table_id",
                schema: "ops",
                table: "floor_plan_markers",
                column: "table_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM ops.restaurant_floor_plans)
                        OR EXISTS (SELECT 1 FROM ops.floor_plan_operations) THEN
                        RAISE EXCEPTION 'Floor plan data must be preserved before rollback.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "floor_plan_images",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "floor_plan_markers",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "floor_plan_operations",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "restaurant_floor_plans",
                schema: "ops");
        }
    }
}
