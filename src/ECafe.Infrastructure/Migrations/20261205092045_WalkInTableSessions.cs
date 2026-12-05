using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class WalkInTableSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "must_vacate_at",
                schema: "ops",
                table: "table_sessions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "opening_request_id",
                schema: "ops",
                table: "table_sessions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "people_count",
                schema: "ops",
                table: "table_sessions",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "table_sessions_opening_request_uidx",
                schema: "ops",
                table: "table_sessions",
                columns: new[] { "restaurant_id", "opening_request_id" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "table_sessions_people_count_check",
                schema: "ops",
                table: "table_sessions",
                sql: "people_count IS NULL OR people_count BETWEEN 1 AND 100");

            migrationBuilder.AddCheckConstraint(
                name: "table_sessions_walk_in_terms_check",
                schema: "ops",
                table: "table_sessions",
                sql: "opening_request_id IS NULL OR (opening_request_id <> '00000000-0000-0000-0000-000000000000'::uuid AND reservation_id IS NULL AND customer_user_id IS NULL AND waiter_user_id IS NOT NULL AND people_count IS NOT NULL AND must_vacate_at IS NOT NULL AND must_vacate_at > opened_at)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "table_sessions_opening_request_uidx",
                schema: "ops",
                table: "table_sessions");

            migrationBuilder.DropCheckConstraint(
                name: "table_sessions_people_count_check",
                schema: "ops",
                table: "table_sessions");

            migrationBuilder.DropCheckConstraint(
                name: "table_sessions_walk_in_terms_check",
                schema: "ops",
                table: "table_sessions");

            migrationBuilder.DropColumn(
                name: "must_vacate_at",
                schema: "ops",
                table: "table_sessions");

            migrationBuilder.DropColumn(
                name: "opening_request_id",
                schema: "ops",
                table: "table_sessions");

            migrationBuilder.DropColumn(
                name: "people_count",
                schema: "ops",
                table: "table_sessions");
        }
    }
}
