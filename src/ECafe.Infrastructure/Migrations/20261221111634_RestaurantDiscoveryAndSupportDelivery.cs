using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RestaurantDiscoveryAndSupportDelivery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "restaurant_id",
                schema: "core",
                table: "mobile_push_deliveries",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.CreateTable(
                name: "audience_email_deliveries",
                schema: "notification",
                columns: table => new
                {
                    NotificationId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    SentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    NextAttemptAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LockedUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LeaseId = table.Column<Guid>(type: "uuid", nullable: true),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    ErrorCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_audience_email_deliveries", x => x.NotificationId);
                    table.ForeignKey(
                        name: "FK_audience_email_deliveries_notifications_NotificationId",
                        column: x => x.NotificationId,
                        principalSchema: "notification",
                        principalTable: "notifications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "restaurant_discoveries",
                schema: "notification",
                columns: table => new
                {
                    RestaurantId = table.Column<int>(type: "integer", nullable: false),
                    RestaurantName = table.Column<string>(type: "text", nullable: false),
                    PublishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    AudienceMaxUserId = table.Column<int>(type: "integer", nullable: false),
                    CursorUserId = table.Column<int>(type: "integer", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_restaurant_discoveries", x => x.RestaurantId);
                    table.CheckConstraint("discovery_cursor_valid", "\"CursorUserId\" >= 0 AND \"AudienceMaxUserId\" >= \"CursorUserId\"");
                    table.ForeignKey(
                        name: "FK_restaurant_discoveries_restaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalSchema: "core",
                        principalTable: "restaurants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_audience_email_deliveries_CompletedAt_NextAttemptAt_LockedU~",
                schema: "notification",
                table: "audience_email_deliveries",
                columns: new[] { "CompletedAt", "NextAttemptAt", "LockedUntil" });

            migrationBuilder.CreateIndex(
                name: "IX_restaurant_discoveries_CompletedAt_RestaurantId",
                schema: "notification",
                table: "restaurant_discoveries",
                columns: new[] { "CompletedAt", "RestaurantId" });
            migrationBuilder.Sql("LOCK TABLE core.restaurants, core.restaurant_contracts IN SHARE ROW EXCLUSIVE MODE;");
            migrationBuilder.Sql(RestaurantDiscovery104Sql.BaselineSql);
            migrationBuilder.Sql(RestaurantDiscovery104Sql.InstallSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                  IF EXISTS (SELECT 1 FROM notification.restaurant_discoveries)
                    OR EXISTS (SELECT 1 FROM notification.audience_email_deliveries)
                    OR EXISTS (SELECT 1 FROM core.mobile_push_deliveries WHERE restaurant_id IS NULL)
                  THEN RAISE EXCEPTION 'Discovery/delivery history exists; refusing destructive downgrade'; END IF;
                END $$;
                """);
            migrationBuilder.Sql(RestaurantDiscovery104Sql.RemoveSql);
            migrationBuilder.DropTable(
                name: "audience_email_deliveries",
                schema: "notification");

            migrationBuilder.DropTable(
                name: "restaurant_discoveries",
                schema: "notification");

            migrationBuilder.AlterColumn<int>(
                name: "restaurant_id",
                schema: "core",
                table: "mobile_push_deliveries",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
