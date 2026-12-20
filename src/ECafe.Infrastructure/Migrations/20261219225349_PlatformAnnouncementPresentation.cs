using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PlatformAnnouncementPresentation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ImageFileId",
                schema: "platform",
                table: "product_announcements",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ButtonLabel",
                schema: "platform",
                table: "product_announcement_texts",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_product_announcements_ImageFileId",
                schema: "platform",
                table: "product_announcements",
                column: "ImageFileId");

            migrationBuilder.AddForeignKey(
                name: "FK_product_announcements_files_ImageFileId",
                schema: "platform",
                table: "product_announcements",
                column: "ImageFileId",
                principalSchema: "common",
                principalTable: "files",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM platform.product_announcements WHERE "ImageFileId" IS NOT NULL)
                       OR EXISTS (SELECT 1 FROM platform.product_announcement_texts WHERE "ButtonLabel" IS NOT NULL) THEN
                        RAISE EXCEPTION 'Announcement presentation rollback requires an explicit data migration.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_product_announcements_files_ImageFileId",
                schema: "platform",
                table: "product_announcements");

            migrationBuilder.DropIndex(
                name: "IX_product_announcements_ImageFileId",
                schema: "platform",
                table: "product_announcements");

            migrationBuilder.DropColumn(
                name: "ImageFileId",
                schema: "platform",
                table: "product_announcements");

            migrationBuilder.DropColumn(
                name: "ButtonLabel",
                schema: "platform",
                table: "product_announcement_texts");
        }
    }
}
