using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AnnouncementRestaurantTargets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RestaurantId",
                schema: "platform",
                table: "product_announcements",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TargetPath",
                schema: "platform",
                table: "product_announcements",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_product_announcements_RestaurantId",
                schema: "platform",
                table: "product_announcements",
                column: "RestaurantId");

            migrationBuilder.AddForeignKey(
                name: "FK_product_announcements_restaurants_RestaurantId",
                schema: "platform",
                table: "product_announcements",
                column: "RestaurantId",
                principalSchema: "core",
                principalTable: "restaurants",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM platform.product_announcements
                        WHERE "RestaurantId" IS NOT NULL OR "TargetPath" IS NOT NULL OR "Destination" = 'InternalLink') THEN
                        RAISE EXCEPTION 'Announcement target rollback requires an explicit data migration.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_product_announcements_restaurants_RestaurantId",
                schema: "platform",
                table: "product_announcements");

            migrationBuilder.DropIndex(
                name: "IX_product_announcements_RestaurantId",
                schema: "platform",
                table: "product_announcements");

            migrationBuilder.DropColumn(
                name: "RestaurantId",
                schema: "platform",
                table: "product_announcements");

            migrationBuilder.DropColumn(
                name: "TargetPath",
                schema: "platform",
                table: "product_announcements");
        }
    }
}
