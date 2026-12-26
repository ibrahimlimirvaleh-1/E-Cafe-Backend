using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddClosedSaleCorrections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "closed_sale_corrections",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_user_id = table.Column<int>(type: "integer", nullable: false),
                    restaurant_id = table.Column<int>(type: "integer", nullable: false),
                    table_session_id = table.Column<int>(type: "integer", nullable: false),
                    order_id = table.Column<int>(type: "integer", nullable: false),
                    order_item_id = table.Column<int>(type: "integer", nullable: false),
                    sales_waiter_id = table.Column<int>(type: "integer", nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    expected_remaining_quantity = table.Column<int>(type: "integer", nullable: false),
                    sales_reduction = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    commission_rate = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    commission_reduction = table.Column<decimal>(type: "numeric(16,6)", precision: 16, scale: 6, nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    recorded_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_closed_sale_corrections", x => x.id);
                    table.CheckConstraint("closed_sale_correction_amounts_ck", "quantity > 0 AND expected_remaining_quantity >= quantity AND sales_reduction > 0 AND commission_rate BETWEEN 0 AND 100 AND commission_reduction = sales_reduction * commission_rate / 100");
                    table.CheckConstraint("closed_sale_correction_reason_ck", "kind IN ('wrong-sale', 'duplicate-sale') AND length(btrim(reason)) > 0 AND request_id <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.ForeignKey(
                        name: "FK_closed_sale_corrections_order_items_order_item_id",
                        column: x => x.order_item_id,
                        principalSchema: "ops",
                        principalTable: "order_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_closed_sale_corrections_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "ops",
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_closed_sale_corrections_restaurants_restaurant_id",
                        column: x => x.restaurant_id,
                        principalSchema: "core",
                        principalTable: "restaurants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_closed_sale_corrections_table_sessions_table_session_id",
                        column: x => x.table_session_id,
                        principalSchema: "ops",
                        principalTable: "table_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_closed_sale_corrections_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_closed_sale_corrections_users_sales_waiter_id",
                        column: x => x.sales_waiter_id,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_closed_sale_corrections_actor_user_id_request_id",
                schema: "ops",
                table: "closed_sale_corrections",
                columns: new[] { "actor_user_id", "request_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_closed_sale_corrections_order_id",
                schema: "ops",
                table: "closed_sale_corrections",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "IX_closed_sale_corrections_order_item_id",
                schema: "ops",
                table: "closed_sale_corrections",
                column: "order_item_id");

            migrationBuilder.CreateIndex(
                name: "IX_closed_sale_corrections_restaurant_id_recorded_at_utc_id",
                schema: "ops",
                table: "closed_sale_corrections",
                columns: new[] { "restaurant_id", "recorded_at_utc", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_closed_sale_corrections_sales_waiter_id",
                schema: "ops",
                table: "closed_sale_corrections",
                column: "sales_waiter_id");

            migrationBuilder.CreateIndex(
                name: "IX_closed_sale_corrections_table_session_id",
                schema: "ops",
                table: "closed_sale_corrections",
                column: "table_session_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM ops.closed_sale_corrections) THEN
                        RAISE EXCEPTION 'Cannot remove recorded closed sale correction history';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "closed_sale_corrections",
                schema: "ops");
        }
    }
}
