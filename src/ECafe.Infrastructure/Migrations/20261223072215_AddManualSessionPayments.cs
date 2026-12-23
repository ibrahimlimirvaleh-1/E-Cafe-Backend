using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddManualSessionPayments : Migration
    {
        /// <summary>Köhnə payment-ləri saxlayaraq fiziki qəbul metadata və əməliyyat qəbzi cədvəlini əlavə edir.</summary>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "cash_received_amount",
                schema: "billing",
                table: "payments",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_manual",
                schema: "billing",
                table: "payments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "manual_request_id",
                schema: "billing",
                table: "payments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "manual_settlement_operations",
                schema: "billing",
                columns: table => new
                {
                    actor_user_id = table.Column<int>(type: "integer", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    restaurant_id = table.Column<int>(type: "integer", nullable: false),
                    table_session_id = table.Column<int>(type: "integer", nullable: false),
                    body = table.Column<string>(type: "jsonb", nullable: false),
                    result = table.Column<string>(type: "jsonb", nullable: false),
                    recorded_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_manual_settlement_operations", x => new { x.actor_user_id, x.request_id });
                    table.ForeignKey(
                        name: "FK_manual_settlement_operations_restaurants_restaurant_id",
                        column: x => x.restaurant_id,
                        principalSchema: "core",
                        principalTable: "restaurants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_manual_settlement_operations_table_sessions_table_session_id",
                        column: x => x.table_session_id,
                        principalSchema: "ops",
                        principalTable: "table_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_manual_settlement_operations_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.UpdateData(
                schema: "auth",
                table: "statuses",
                keyColumn: "id",
                keyValue: 4001,
                column: "IsDeleted",
                value: false);

            migrationBuilder.UpdateData(
                schema: "auth",
                table: "statuses",
                keyColumn: "id",
                keyValue: 4002,
                column: "IsDeleted",
                value: false);

            migrationBuilder.CreateIndex(
                name: "IX_payments_created_by_user_id_manual_request_id_payment_metho~",
                schema: "billing",
                table: "payments",
                columns: new[] { "created_by_user_id", "manual_request_id", "payment_method_id" },
                unique: true,
                filter: "manual_request_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "payments_manual_record_check",
                schema: "billing",
                table: "payments",
                sql: "(NOT is_manual AND manual_request_id IS NULL AND cash_received_amount IS NULL) OR (is_manual AND manual_request_id IS NOT NULL AND manual_request_id <> '00000000-0000-0000-0000-000000000000'::uuid AND table_session_id IS NOT NULL AND created_by_user_id IS NOT NULL AND amount > 0 AND provider_name IS NULL AND provider_ref IS NULL AND payment_status_id = 3002 AND paid_at IS NOT NULL AND ((payment_method_id = 4001 AND cash_received_amount IS NOT NULL AND cash_received_amount >= amount) OR (payment_method_id = 4002 AND cash_received_amount IS NULL)))");

            migrationBuilder.CreateIndex(
                name: "IX_manual_settlement_operations_restaurant_id",
                schema: "billing",
                table: "manual_settlement_operations",
                column: "restaurant_id");

            migrationBuilder.CreateIndex(
                name: "IX_manual_settlement_operations_table_session_id",
                schema: "billing",
                table: "manual_settlement_operations",
                column: "table_session_id");
        }

        /// <summary>Yeni maliyyə tarixçəsi varsa dağıdıcı rollback-i rədd edir; yalnız boş model əlavəsini geri alır.</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM billing.manual_settlement_operations)
                       OR EXISTS (SELECT 1 FROM billing.payments WHERE is_manual) THEN
                        RAISE EXCEPTION 'Manual payment history exists; destructive rollback is not allowed.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "manual_settlement_operations",
                schema: "billing");

            migrationBuilder.DropIndex(
                name: "IX_payments_created_by_user_id_manual_request_id_payment_metho~",
                schema: "billing",
                table: "payments");

            migrationBuilder.DropCheckConstraint(
                name: "payments_manual_record_check",
                schema: "billing",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "cash_received_amount",
                schema: "billing",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "is_manual",
                schema: "billing",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "manual_request_id",
                schema: "billing",
                table: "payments");

            migrationBuilder.UpdateData(
                schema: "auth",
                table: "statuses",
                keyColumn: "id",
                keyValue: 4001,
                column: "IsDeleted",
                value: true);

            migrationBuilder.UpdateData(
                schema: "auth",
                table: "statuses",
                keyColumn: "id",
                keyValue: 4002,
                column: "IsDeleted",
                value: true);
        }
    }
}
