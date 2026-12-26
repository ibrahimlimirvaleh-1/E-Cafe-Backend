using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddServedSaleCommission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "commission_accrued_at",
                schema: "ops",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "commission_rate_percent",
                schema: "ops",
                table: "orders",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "commission_waiter_id",
                schema: "ops",
                table: "orders",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "commission_basis_at_serving",
                schema: "ops",
                table: "order_items",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "orders_commission_snapshot_ck",
                schema: "ops",
                table: "orders",
                sql: "(commission_waiter_id IS NULL AND commission_rate_percent IS NULL AND commission_accrued_at IS NULL) OR (commission_waiter_id IS NOT NULL AND commission_waiter_id > 0 AND commission_rate_percent IS NOT NULL AND commission_rate_percent BETWEEN 0 AND 100 AND served_at IS NOT NULL AND (commission_accrued_at IS NULL OR commission_accrued_at >= served_at))");

            migrationBuilder.AddCheckConstraint(
                name: "order_items_commission_basis_ck",
                schema: "ops",
                table: "order_items",
                sql: "commission_basis_at_serving IS NULL OR commission_basis_at_serving >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM ops.orders WHERE commission_waiter_id IS NOT NULL)
                       OR EXISTS (SELECT 1 FROM ops.order_items WHERE commission_basis_at_serving IS NOT NULL) THEN
                        RAISE EXCEPTION 'Cannot remove recorded service commission history';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "orders_commission_snapshot_ck",
                schema: "ops",
                table: "orders");

            migrationBuilder.DropCheckConstraint(
                name: "order_items_commission_basis_ck",
                schema: "ops",
                table: "order_items");

            migrationBuilder.DropColumn(
                name: "commission_accrued_at",
                schema: "ops",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "commission_rate_percent",
                schema: "ops",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "commission_waiter_id",
                schema: "ops",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "commission_basis_at_serving",
                schema: "ops",
                table: "order_items");
        }
    }
}
