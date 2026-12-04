using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrderStockReservations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "stock_reserved_at",
                schema: "ops",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "quantity_reserved",
                schema: "inventory",
                table: "inventory_items",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "order_stock_reservations",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    restaurant_id = table.Column<int>(type: "integer", nullable: false),
                    order_id = table.Column<int>(type: "integer", nullable: false),
                    order_item_id = table.Column<int>(type: "integer", nullable: false),
                    item_id = table.Column<int>(type: "integer", nullable: false),
                    order_item_quantity = table.Column<int>(type: "integer", nullable: false),
                    inventory_item_id = table.Column<int>(type: "integer", nullable: false),
                    unit_id = table.Column<int>(type: "integer", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    state = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_order_stock_reservations", x => x.id);
                    table.CheckConstraint("order_stock_reservations_quantity_check", "quantity > 0 AND order_item_quantity > 0");
                    table.CheckConstraint("order_stock_reservations_state_check", "(state = 1 AND completed_at IS NULL) OR (state IN (2, 3) AND completed_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_order_stock_reservations_inventory_items_inventory_item_id",
                        column: x => x.inventory_item_id,
                        principalSchema: "inventory",
                        principalTable: "inventory_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_order_stock_reservations_order_items_order_item_id",
                        column: x => x.order_item_id,
                        principalSchema: "ops",
                        principalTable: "order_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_order_stock_reservations_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "ops",
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_order_stock_reservations_restaurants_restaurant_id",
                        column: x => x.restaurant_id,
                        principalSchema: "core",
                        principalTable: "restaurants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_order_stock_reservations_units_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "inventory",
                        principalTable: "units",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "inventory_items_reserved_quantity_check",
                schema: "inventory",
                table: "inventory_items",
                sql: "quantity_reserved >= 0 AND quantity_reserved <= quantity_on_hand");

            migrationBuilder.CreateIndex(
                name: "IX_order_stock_reservations_inventory_item_id",
                schema: "inventory",
                table: "order_stock_reservations",
                column: "inventory_item_id");

            migrationBuilder.CreateIndex(
                name: "IX_order_stock_reservations_order_id",
                schema: "inventory",
                table: "order_stock_reservations",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "IX_order_stock_reservations_order_item_id_inventory_item_id",
                schema: "inventory",
                table: "order_stock_reservations",
                columns: new[] { "order_item_id", "inventory_item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_order_stock_reservations_restaurant_id_order_id",
                schema: "inventory",
                table: "order_stock_reservations",
                columns: new[] { "restaurant_id", "order_id" });

            migrationBuilder.CreateIndex(
                name: "IX_order_stock_reservations_unit_id",
                schema: "inventory",
                table: "order_stock_reservations",
                column: "unit_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "order_stock_reservations",
                schema: "inventory");

            migrationBuilder.DropCheckConstraint(
                name: "inventory_items_reserved_quantity_check",
                schema: "inventory",
                table: "inventory_items");

            migrationBuilder.DropColumn(
                name: "stock_reserved_at",
                schema: "ops",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "quantity_reserved",
                schema: "inventory",
                table: "inventory_items");
        }
    }
}
