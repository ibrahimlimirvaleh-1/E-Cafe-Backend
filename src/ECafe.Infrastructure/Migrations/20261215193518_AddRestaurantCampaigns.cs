using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRestaurantCampaigns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "restaurant_campaigns",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RestaurantId = table.Column<int>(type: "integer", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreationFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Body = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    ImageFileId = table.Column<int>(type: "integer", nullable: true),
                    IsPublished = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    PublishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedByUserId = table.Column<int>(type: "integer", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_restaurant_campaigns", x => x.Id);
                    table.CheckConstraint("campaign_publication_consistent", "\"IsPublished\" = (\"PublishedAt\" IS NOT NULL)");
                    table.CheckConstraint("campaign_version_positive", "\"Version\" > 0");
                    table.ForeignKey(
                        name: "FK_restaurant_campaigns_files_ImageFileId",
                        column: x => x.ImageFileId,
                        principalSchema: "common",
                        principalTable: "files",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_restaurant_campaigns_restaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalSchema: "core",
                        principalTable: "restaurants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_restaurant_campaigns_users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_restaurant_campaigns_users_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_restaurant_campaigns_CreatedByUserId",
                schema: "core",
                table: "restaurant_campaigns",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_restaurant_campaigns_ImageFileId",
                schema: "core",
                table: "restaurant_campaigns",
                column: "ImageFileId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_restaurant_campaigns_RestaurantId_IsPublished_Id",
                schema: "core",
                table: "restaurant_campaigns",
                columns: new[] { "RestaurantId", "IsPublished", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_restaurant_campaigns_RestaurantId_RequestId",
                schema: "core",
                table: "restaurant_campaigns",
                columns: new[] { "RestaurantId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_restaurant_campaigns_UpdatedByUserId",
                schema: "core",
                table: "restaurant_campaigns",
                column: "UpdatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "restaurant_campaigns",
                schema: "core");
        }
    }
}
