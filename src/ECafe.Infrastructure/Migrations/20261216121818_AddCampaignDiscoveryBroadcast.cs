using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCampaignDiscoveryBroadcast : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PublicationVersion",
                schema: "core",
                table: "restaurant_campaigns",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "campaign_email_preferences",
                schema: "notification",
                columns: table => new
                {
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    EmailEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_campaign_email_preferences", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_campaign_email_preferences_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "campaign_publications",
                schema: "notification",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CampaignId = table.Column<int>(type: "integer", nullable: false),
                    CampaignVersion = table.Column<int>(type: "integer", nullable: false),
                    PublishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SnapshotJson = table.Column<string>(type: "jsonb", nullable: false),
                    AudienceMaxUserId = table.Column<int>(type: "integer", nullable: false),
                    CursorUserId = table.Column<int>(type: "integer", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_campaign_publications", x => x.Id);
                    table.CheckConstraint("publication_cursor_valid", "\"CursorUserId\" >= 0 AND \"AudienceMaxUserId\" >= \"CursorUserId\"");
                    table.CheckConstraint("publication_version_positive", "\"CampaignVersion\" > 0");
                    table.ForeignKey(
                        name: "FK_campaign_publications_restaurant_campaigns_CampaignId",
                        column: x => x.CampaignId,
                        principalSchema: "core",
                        principalTable: "restaurant_campaigns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "campaign_broadcast_recipients",
                schema: "notification",
                columns: table => new
                {
                    PublicationId = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    NotificationId = table.Column<int>(type: "integer", nullable: false),
                    Language = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    EmailAttempts = table.Column<int>(type: "integer", nullable: false),
                    EmailCompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    EmailSentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    EmailNextAttemptAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    EmailLockedUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    EmailLeaseId = table.Column<Guid>(type: "uuid", nullable: true),
                    EmailErrorCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_campaign_broadcast_recipients", x => new { x.PublicationId, x.UserId });
                    table.ForeignKey(
                        name: "FK_campaign_broadcast_recipients_campaign_publications_Publica~",
                        column: x => x.PublicationId,
                        principalSchema: "notification",
                        principalTable: "campaign_publications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_campaign_broadcast_recipients_notifications_NotificationId",
                        column: x => x.NotificationId,
                        principalSchema: "notification",
                        principalTable: "notifications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_campaign_broadcast_recipients_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_campaign_broadcast_recipients_EmailCompletedAt_EmailNextAtt~",
                schema: "notification",
                table: "campaign_broadcast_recipients",
                columns: new[] { "EmailCompletedAt", "EmailNextAttemptAt", "EmailLockedUntil" });

            migrationBuilder.CreateIndex(
                name: "IX_campaign_broadcast_recipients_NotificationId",
                schema: "notification",
                table: "campaign_broadcast_recipients",
                column: "NotificationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_campaign_broadcast_recipients_UserId",
                schema: "notification",
                table: "campaign_broadcast_recipients",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_campaign_publications_CampaignId_CampaignVersion",
                schema: "notification",
                table: "campaign_publications",
                columns: new[] { "CampaignId", "CampaignVersion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_campaign_publications_CompletedAt_Id",
                schema: "notification",
                table: "campaign_publications",
                columns: new[] { "CompletedAt", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "campaign_broadcast_recipients",
                schema: "notification");

            migrationBuilder.DropTable(
                name: "campaign_email_preferences",
                schema: "notification");

            migrationBuilder.DropTable(
                name: "campaign_publications",
                schema: "notification");

            migrationBuilder.DropColumn(
                name: "PublicationVersion",
                schema: "core",
                table: "restaurant_campaigns");
        }
    }
}
