using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RestaurantVisitReviews146 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_reviews_RestaurantId",
                schema: "review",
                table: "reviews");

            migrationBuilder.DropIndex(
                name: "IX_reviews_UserId_RestaurantId",
                schema: "review",
                table: "reviews");

            migrationBuilder.AddColumn<int>(
                name: "TableSessionId",
                schema: "review",
                table: "reviews",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "review_reactions",
                schema: "review",
                columns: table => new
                {
                    ReviewId = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    IsLiked = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_review_reactions", x => new { x.ReviewId, x.UserId });
                    table.ForeignKey(
                        name: "FK_review_reactions_reviews_ReviewId",
                        column: x => x.ReviewId,
                        principalSchema: "review",
                        principalTable: "reviews",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_review_reactions_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "review_replies",
                schema: "review",
                columns: table => new
                {
                    ReviewId = table.Column<int>(type: "integer", nullable: false),
                    Body = table.Column<string>(type: "text", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    ChangedByUserId = table.Column<int>(type: "integer", nullable: false),
                    ChangedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsEdited = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_review_replies", x => x.ReviewId);
                    table.ForeignKey(
                        name: "FK_review_replies_reviews_ReviewId",
                        column: x => x.ReviewId,
                        principalSchema: "review",
                        principalTable: "reviews",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_review_replies_users_ChangedByUserId",
                        column: x => x.ChangedByUserId,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "review_reports",
                schema: "review",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ReviewId = table.Column<int>(type: "integer", nullable: false),
                    ReportedByUserId = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_review_reports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_review_reports_reviews_ReviewId",
                        column: x => x.ReviewId,
                        principalSchema: "review",
                        principalTable: "reviews",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_review_reports_users_ReportedByUserId",
                        column: x => x.ReportedByUserId,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "review_visits",
                schema: "review",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    IsRestricted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_review_visits", x => x.Id);
                    table.CheckConstraint("review_visit_version", "\"Version\" > 0");
                    table.ForeignKey(
                        name: "FK_review_visits_table_sessions_Id",
                        column: x => x.Id,
                        principalSchema: "ops",
                        principalTable: "table_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "review_operations",
                schema: "review",
                columns: table => new
                {
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    RestaurantId = table.Column<int>(type: "integer", nullable: false),
                    TableSessionId = table.Column<int>(type: "integer", nullable: false),
                    ReviewId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    AppliedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_review_operations", x => new { x.UserId, x.RequestId });
                    table.ForeignKey(
                        name: "FK_review_operations_restaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalSchema: "core",
                        principalTable: "restaurants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_review_operations_review_visits_TableSessionId",
                        column: x => x.TableSessionId,
                        principalSchema: "review",
                        principalTable: "review_visits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_review_operations_reviews_ReviewId",
                        column: x => x.ReviewId,
                        principalSchema: "review",
                        principalTable: "reviews",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_review_operations_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "auth",
                table: "permissions",
                columns: new[] { "id", "CreatedAt", "CreatedBy", "DeletedAt", "DeletedBy", "IsDeleted", "name", "UpdatedAt", "UpdatedBy" },
                values: new object[] { 33, new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "", null, null, false, "Restoran rəylərini moderasiya etmək", null, null });

            migrationBuilder.InsertData(
                schema: "auth",
                table: "role_permisions",
                columns: new[] { "permission_id", "role_id", "CreatedAt", "CreatedBy", "DeletedAt", "DeletedBy", "Id", "IsDeleted", "UpdatedAt", "UpdatedBy" },
                values: new object[] { 33, 1, new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "", null, null, 0, false, null, null });

            migrationBuilder.CreateIndex(
                name: "IX_reviews_RestaurantId_Id",
                schema: "review",
                table: "reviews",
                columns: new[] { "RestaurantId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_reviews_TableSessionId",
                schema: "review",
                table: "reviews",
                column: "TableSessionId",
                unique: true,
                filter: "\"TableSessionId\" IS NOT NULL AND \"IsDeleted\" = FALSE");

            migrationBuilder.CreateIndex(
                name: "IX_reviews_UserId",
                schema: "review",
                table: "reviews",
                column: "UserId");

            migrationBuilder.AddCheckConstraint(
                name: "review_rating_range",
                schema: "review",
                table: "reviews",
                sql: "\"TableSessionId\" IS NULL OR \"Rating\" BETWEEN 1 AND 5");

            migrationBuilder.CreateIndex(
                name: "IX_review_operations_RestaurantId",
                schema: "review",
                table: "review_operations",
                column: "RestaurantId");

            migrationBuilder.CreateIndex(
                name: "IX_review_operations_ReviewId",
                schema: "review",
                table: "review_operations",
                column: "ReviewId");

            migrationBuilder.CreateIndex(
                name: "IX_review_operations_TableSessionId",
                schema: "review",
                table: "review_operations",
                column: "TableSessionId");

            migrationBuilder.CreateIndex(
                name: "IX_review_reactions_UserId",
                schema: "review",
                table: "review_reactions",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_review_replies_ChangedByUserId",
                schema: "review",
                table: "review_replies",
                column: "ChangedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_review_reports_ReportedByUserId",
                schema: "review",
                table: "review_reports",
                column: "ReportedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_review_reports_ReviewId_Id",
                schema: "review",
                table: "review_reports",
                columns: new[] { "ReviewId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_reviews_review_visits_TableSessionId",
                schema: "review",
                table: "reviews",
                column: "TableSessionId",
                principalSchema: "review",
                principalTable: "review_visits",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Köhnə unikal qaydaya sığmayan rəyləri səssiz silmir; operator əvvəl ayrıca bərpa planını qiymətləndirməlidir.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                  IF EXISTS (SELECT 1 FROM review.review_visits)
                     OR EXISTS (SELECT 1 FROM review.reviews GROUP BY "UserId", "RestaurantId" HAVING COUNT(*) > 1) THEN
                    RAISE EXCEPTION 'Review rollback requires a reviewed data-preservation plan for persisted visits';
                  END IF;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_reviews_review_visits_TableSessionId",
                schema: "review",
                table: "reviews");

            migrationBuilder.DropTable(
                name: "review_operations",
                schema: "review");

            migrationBuilder.DropTable(
                name: "review_reactions",
                schema: "review");

            migrationBuilder.DropTable(
                name: "review_replies",
                schema: "review");

            migrationBuilder.DropTable(
                name: "review_reports",
                schema: "review");

            migrationBuilder.DropTable(
                name: "review_visits",
                schema: "review");

            migrationBuilder.DropIndex(
                name: "IX_reviews_RestaurantId_Id",
                schema: "review",
                table: "reviews");

            migrationBuilder.DropIndex(
                name: "IX_reviews_TableSessionId",
                schema: "review",
                table: "reviews");

            migrationBuilder.DropIndex(
                name: "IX_reviews_UserId",
                schema: "review",
                table: "reviews");

            migrationBuilder.DropCheckConstraint(
                name: "review_rating_range",
                schema: "review",
                table: "reviews");

            migrationBuilder.DeleteData(
                schema: "auth",
                table: "role_permisions",
                keyColumns: new[] { "permission_id", "role_id" },
                keyValues: new object[] { 33, 1 });

            migrationBuilder.DeleteData(
                schema: "auth",
                table: "permissions",
                keyColumn: "id",
                keyValue: 33);

            migrationBuilder.DropColumn(
                name: "TableSessionId",
                schema: "review",
                table: "reviews");

            migrationBuilder.CreateIndex(
                name: "IX_reviews_RestaurantId",
                schema: "review",
                table: "reviews",
                column: "RestaurantId");

            migrationBuilder.CreateIndex(
                name: "IX_reviews_UserId_RestaurantId",
                schema: "review",
                table: "reviews",
                columns: new[] { "UserId", "RestaurantId" },
                unique: true);
        }
    }
}
