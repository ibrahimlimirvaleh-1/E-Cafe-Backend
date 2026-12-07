using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddManagerOrderRefunds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "order_line_snapshot",
                schema: "billing",
                table: "payments",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "order_refunds",
                schema: "billing",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RestaurantId = table.Column<int>(type: "integer", nullable: false),
                    OrderId = table.Column<int>(type: "integer", nullable: false),
                    TableSessionId = table.Column<int>(type: "integer", nullable: false),
                    SourcePaymentId = table.Column<int>(type: "integer", nullable: false),
                    ActorUserId = table.Column<int>(type: "integer", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    QuoteFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    ManagerNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    CurrencyCode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    IsTest = table.Column<bool>(type: "boolean", nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    ProviderReference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    RequestedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastCheckedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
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
                    table.PrimaryKey("PK_order_refunds", x => x.Id);
                    table.CheckConstraint("order_refunds_amount_check", "\"Amount\" > 0");
                    table.CheckConstraint("order_refunds_completion_check", "(\"State\" IN (3,4)) = (\"CompletedAt\" IS NOT NULL)");
                    table.CheckConstraint("order_refunds_state_check", "\"State\" IN (1,2,3,4)");
                    table.CheckConstraint("order_refunds_test_check", "\"IsTest\" = TRUE");
                    table.ForeignKey(
                        name: "FK_order_refunds_orders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "ops",
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_order_refunds_payments_SourcePaymentId",
                        column: x => x.SourcePaymentId,
                        principalSchema: "billing",
                        principalTable: "payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_order_refunds_restaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalSchema: "core",
                        principalTable: "restaurants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_order_refunds_table_sessions_TableSessionId",
                        column: x => x.TableSessionId,
                        principalSchema: "ops",
                        principalTable: "table_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_order_refunds_users_ActorUserId",
                        column: x => x.ActorUserId,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "order_refund_lines",
                schema: "billing",
                columns: table => new
                {
                    OrderRefundId = table.Column<int>(type: "integer", nullable: false),
                    OrderItemId = table.Column<int>(type: "integer", nullable: false),
                    NameSnapshot = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_order_refund_lines", x => new { x.OrderRefundId, x.OrderItemId });
                    table.CheckConstraint("order_refund_lines_amount_quantity_check", "\"Quantity\" > 0 AND \"Amount\" > 0");
                    table.ForeignKey(
                        name: "FK_order_refund_lines_order_items_OrderItemId",
                        column: x => x.OrderItemId,
                        principalSchema: "ops",
                        principalTable: "order_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_order_refund_lines_order_refunds_OrderRefundId",
                        column: x => x.OrderRefundId,
                        principalSchema: "billing",
                        principalTable: "order_refunds",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_order_refund_lines_OrderItemId",
                schema: "billing",
                table: "order_refund_lines",
                column: "OrderItemId");

            migrationBuilder.CreateIndex(
                name: "IX_order_refunds_ActorUserId",
                schema: "billing",
                table: "order_refunds",
                column: "ActorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_order_refunds_OrderId",
                schema: "billing",
                table: "order_refunds",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_order_refunds_RestaurantId_OrderId_RequestedAt",
                schema: "billing",
                table: "order_refunds",
                columns: new[] { "RestaurantId", "OrderId", "RequestedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_order_refunds_RestaurantId_RequestId",
                schema: "billing",
                table: "order_refunds",
                columns: new[] { "RestaurantId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_order_refunds_TableSessionId",
                schema: "billing",
                table: "order_refunds",
                column: "TableSessionId");

            migrationBuilder.CreateIndex(
                name: "order_refunds_one_active_payment",
                schema: "billing",
                table: "order_refunds",
                column: "SourcePaymentId",
                unique: true,
                filter: "\"State\" IN (1,2)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                  IF EXISTS (SELECT 1 FROM billing.order_refunds) OR
                     EXISTS (SELECT 1 FROM billing.payments WHERE order_line_snapshot IS NOT NULL) THEN
                    RAISE EXCEPTION 'Refund history or payment allocation exists; downgrade would lose financial history.';
                  END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "order_refund_lines",
                schema: "billing");

            migrationBuilder.DropTable(
                name: "order_refunds",
                schema: "billing");

            migrationBuilder.DropColumn(
                name: "order_line_snapshot",
                schema: "billing",
                table: "payments");
        }
    }
}
