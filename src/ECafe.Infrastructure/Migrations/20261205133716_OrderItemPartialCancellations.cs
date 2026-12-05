using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrderItemPartialCancellations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "released_quantity",
                schema: "inventory",
                table: "order_stock_reservations",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "cancelled_quantity",
                schema: "ops",
                table: "order_items",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "consumed_quantity_snapshot",
                schema: "ops",
                table: "order_items",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SelectedItemsJson",
                schema: "ops",
                table: "order_cancellation_requests",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "order_item_cancellations",
                schema: "ops",
                columns: table => new
                {
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    RestaurantId = table.Column<int>(type: "integer", nullable: false),
                    OrderId = table.Column<int>(type: "integer", nullable: false),
                    ActorId = table.Column<int>(type: "integer", nullable: false),
                    RequiresKitchenDecision = table.Column<bool>(type: "boolean", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    SelectedItemsJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_order_item_cancellations", x => new { x.RestaurantId, x.RequestId });
                    table.ForeignKey(
                        name: "FK_order_item_cancellations_orders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "ops",
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_order_item_cancellations_restaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalSchema: "core",
                        principalTable: "restaurants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_order_item_cancellations_users_ActorId",
                        column: x => x.ActorId,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "order_stock_reservations_released_quantity_ck",
                schema: "inventory",
                table: "order_stock_reservations",
                sql: "released_quantity >= 0 AND released_quantity <= quantity");

            migrationBuilder.AddCheckConstraint(
                name: "order_items_cancelled_quantity_ck",
                schema: "ops",
                table: "order_items",
                sql: "cancelled_quantity >= 0 AND cancelled_quantity <= quantity AND (consumed_quantity_snapshot IS NULL OR consumed_quantity_snapshot BETWEEN 0 AND quantity)");

            migrationBuilder.CreateIndex(
                name: "IX_order_item_cancellations_ActorId",
                schema: "ops",
                table: "order_item_cancellations",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_order_item_cancellations_OrderId",
                schema: "ops",
                table: "order_item_cancellations",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_order_item_cancellations_RestaurantId_OrderId",
                schema: "ops",
                table: "order_item_cancellations",
                columns: new[] { "RestaurantId", "OrderId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Qismən ləğv tarixçəsini itirib əvvəlki hesab məbləğini səssiz bərpa etməyə icazə verilmir.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM ops.order_item_cancellations) OR
                       EXISTS (SELECT 1 FROM ops.order_items WHERE cancelled_quantity > 0) THEN
                        RAISE EXCEPTION 'Partial cancellation history exists; restore a verified backup instead of dropping financial history.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "order_item_cancellations",
                schema: "ops");

            migrationBuilder.DropCheckConstraint(
                name: "order_stock_reservations_released_quantity_ck",
                schema: "inventory",
                table: "order_stock_reservations");

            migrationBuilder.DropCheckConstraint(
                name: "order_items_cancelled_quantity_ck",
                schema: "ops",
                table: "order_items");

            migrationBuilder.DropColumn(
                name: "released_quantity",
                schema: "inventory",
                table: "order_stock_reservations");

            migrationBuilder.DropColumn(
                name: "cancelled_quantity",
                schema: "ops",
                table: "order_items");

            migrationBuilder.DropColumn(
                name: "consumed_quantity_snapshot",
                schema: "ops",
                table: "order_items");

            migrationBuilder.DropColumn(
                name: "SelectedItemsJson",
                schema: "ops",
                table: "order_cancellation_requests");
        }
    }
}
