using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReservationSelectionStorage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "preselection_request_hash",
                schema: "ops",
                table: "reservations",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "preselection_request_id",
                schema: "ops",
                table: "reservations",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "reservation_selection_revisions",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    reservation_id = table.Column<int>(type: "integer", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    actor_user_id = table.Column<int>(type: "integer", nullable: false),
                    changed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reservation_selection_revisions", x => x.id);
                    table.CheckConstraint("ck_selection_revision_positive", "revision > 0");
                    table.ForeignKey(
                        name: "FK_reservation_selection_revisions_reservations_reservation_id",
                        column: x => x.reservation_id,
                        principalSchema: "ops",
                        principalTable: "reservations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_reservation_selection_revisions_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reservation_selection_lines",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    revision_id = table.Column<int>(type: "integer", nullable: false),
                    item_id = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    initial_unit_price = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reservation_selection_lines", x => x.id);
                    table.CheckConstraint("ck_selection_price_nonnegative", "initial_unit_price >= 0");
                    table.CheckConstraint("ck_selection_quantity_positive", "quantity > 0");
                    table.ForeignKey(
                        name: "FK_reservation_selection_lines_reservation_selection_revisions~",
                        column: x => x.revision_id,
                        principalSchema: "ops",
                        principalTable: "reservation_selection_revisions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_reservations_restaurant_id_customer_user_id_preselection_re~",
                schema: "ops",
                table: "reservations",
                columns: new[] { "restaurant_id", "customer_user_id", "preselection_request_id" },
                unique: true,
                filter: "preselection_request_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_reservation_selection_lines_revision_id_item_id",
                schema: "ops",
                table: "reservation_selection_lines",
                columns: new[] { "revision_id", "item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_reservation_selection_revisions_actor_user_id",
                schema: "ops",
                table: "reservation_selection_revisions",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_reservation_selection_revisions_reservation_id_request_id",
                schema: "ops",
                table: "reservation_selection_revisions",
                columns: new[] { "reservation_id", "request_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_reservation_selection_revisions_reservation_id_revision",
                schema: "ops",
                table: "reservation_selection_revisions",
                columns: new[] { "reservation_id", "revision" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "reservation_selection_lines",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "reservation_selection_revisions",
                schema: "ops");

            migrationBuilder.DropIndex(
                name: "IX_reservations_restaurant_id_customer_user_id_preselection_re~",
                schema: "ops",
                table: "reservations");

            migrationBuilder.DropColumn(
                name: "preselection_request_hash",
                schema: "ops",
                table: "reservations");

            migrationBuilder.DropColumn(
                name: "preselection_request_id",
                schema: "ops",
                table: "reservations");
        }
    }
}
