using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddVisitFeedbackReviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "visit_feedback_targets",
                schema: "review",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    VisitId = table.Column<int>(type: "integer", nullable: false),
                    ItemId = table.Column<int>(type: "integer", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    IsRestricted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_visit_feedback_targets", x => x.Id);
                    table.CheckConstraint("visit_feedback_target_version_nonnegative", "\"Version\" >= 0");
                    table.ForeignKey(
                        name: "FK_visit_feedback_targets_items_ItemId",
                        column: x => x.ItemId,
                        principalSchema: "catalog",
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_visit_feedback_targets_table_sessions_VisitId",
                        column: x => x.VisitId,
                        principalSchema: "ops",
                        principalTable: "table_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "visit_feedback_reviews",
                schema: "review",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TargetId = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    Rating = table.Column<decimal>(type: "numeric", nullable: false),
                    Comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    EditedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReplyBody = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RepliedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<string>(type: "text", nullable: false),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DeletedBy = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_visit_feedback_reviews", x => x.Id);
                    table.CheckConstraint("visit_feedback_rating_range", "\"Rating\" BETWEEN 1 AND 5");
                    table.CheckConstraint("visit_feedback_reply_pair", "(\"ReplyBody\" IS NULL) = (\"RepliedAt\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_visit_feedback_reviews_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_visit_feedback_reviews_visit_feedback_targets_TargetId",
                        column: x => x.TargetId,
                        principalSchema: "review",
                        principalTable: "visit_feedback_targets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "visit_feedback_operations",
                schema: "review",
                columns: table => new
                {
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    RestaurantId = table.Column<int>(type: "integer", nullable: false),
                    ReviewId = table.Column<int>(type: "integer", nullable: false),
                    TargetId = table.Column<int>(type: "integer", nullable: false),
                    VisitId = table.Column<int>(type: "integer", nullable: false),
                    ItemId = table.Column<int>(type: "integer", nullable: true),
                    Audience = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    AppliedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_visit_feedback_operations", x => new { x.UserId, x.RequestId });
                    table.ForeignKey(
                        name: "FK_visit_feedback_operations_restaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalSchema: "core",
                        principalTable: "restaurants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_visit_feedback_operations_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_visit_feedback_operations_visit_feedback_reviews_ReviewId",
                        column: x => x.ReviewId,
                        principalSchema: "review",
                        principalTable: "visit_feedback_reviews",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_visit_feedback_operations_visit_feedback_targets_TargetId",
                        column: x => x.TargetId,
                        principalSchema: "review",
                        principalTable: "visit_feedback_targets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "visit_feedback_reactions",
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
                    table.PrimaryKey("PK_visit_feedback_reactions", x => new { x.ReviewId, x.UserId });
                    table.ForeignKey(
                        name: "FK_visit_feedback_reactions_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_visit_feedback_reactions_visit_feedback_reviews_ReviewId",
                        column: x => x.ReviewId,
                        principalSchema: "review",
                        principalTable: "visit_feedback_reviews",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "visit_feedback_reports",
                schema: "review",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ReviewId = table.Column<int>(type: "integer", nullable: false),
                    ReportedByUserId = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_visit_feedback_reports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_visit_feedback_reports_users_ReportedByUserId",
                        column: x => x.ReportedByUserId,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_visit_feedback_reports_visit_feedback_reviews_ReviewId",
                        column: x => x.ReviewId,
                        principalSchema: "review",
                        principalTable: "visit_feedback_reviews",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_visit_feedback_operations_RestaurantId",
                schema: "review",
                table: "visit_feedback_operations",
                column: "RestaurantId");

            migrationBuilder.CreateIndex(
                name: "IX_visit_feedback_operations_ReviewId",
                schema: "review",
                table: "visit_feedback_operations",
                column: "ReviewId");

            migrationBuilder.CreateIndex(
                name: "IX_visit_feedback_operations_TargetId",
                schema: "review",
                table: "visit_feedback_operations",
                column: "TargetId");

            migrationBuilder.CreateIndex(
                name: "IX_visit_feedback_reactions_UserId",
                schema: "review",
                table: "visit_feedback_reactions",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_visit_feedback_reports_ReportedByUserId",
                schema: "review",
                table: "visit_feedback_reports",
                column: "ReportedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_visit_feedback_reports_ReviewId",
                schema: "review",
                table: "visit_feedback_reports",
                column: "ReviewId");

            migrationBuilder.CreateIndex(
                name: "IX_visit_feedback_reviews_TargetId",
                schema: "review",
                table: "visit_feedback_reviews",
                column: "TargetId",
                unique: true,
                filter: "\"IsDeleted\" = FALSE");

            migrationBuilder.CreateIndex(
                name: "IX_visit_feedback_reviews_UserId",
                schema: "review",
                table: "visit_feedback_reviews",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_visit_feedback_targets_ItemId",
                schema: "review",
                table: "visit_feedback_targets",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_visit_feedback_targets_VisitId",
                schema: "review",
                table: "visit_feedback_targets",
                column: "VisitId",
                unique: true,
                filter: "\"ItemId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_visit_feedback_targets_VisitId_ItemId",
                schema: "review",
                table: "visit_feedback_targets",
                columns: new[] { "VisitId", "ItemId" },
                unique: true,
                filter: "\"ItemId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM review.visit_feedback_targets) THEN
                        RAISE EXCEPTION 'Visit review history exists; this downgrade would delete customer data.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "visit_feedback_operations",
                schema: "review");

            migrationBuilder.DropTable(
                name: "visit_feedback_reactions",
                schema: "review");

            migrationBuilder.DropTable(
                name: "visit_feedback_reports",
                schema: "review");

            migrationBuilder.DropTable(
                name: "visit_feedback_reviews",
                schema: "review");

            migrationBuilder.DropTable(
                name: "visit_feedback_targets",
                schema: "review");
        }
    }
}
