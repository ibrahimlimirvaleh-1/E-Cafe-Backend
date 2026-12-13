using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReservationOrderConversions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "reservation_order_conversions",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    reservation_id = table.Column<int>(type: "integer", nullable: false),
                    order_id = table.Column<int>(type: "integer", nullable: false),
                    consent_id = table.Column<int>(type: "integer", nullable: false),
                    table_session_id = table.Column<int>(type: "integer", nullable: false),
                    actor_user_id = table.Column<int>(type: "integer", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reservation_order_conversions", x => x.id);
                    table.ForeignKey(
                        name: "FK_reservation_order_conversions_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "ops",
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_reservation_order_conversions_reservation_product_consents_~",
                        column: x => x.consent_id,
                        principalSchema: "ops",
                        principalTable: "reservation_product_consents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_reservation_order_conversions_reservations_reservation_id",
                        column: x => x.reservation_id,
                        principalSchema: "ops",
                        principalTable: "reservations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_reservation_order_conversions_table_sessions_table_session_~",
                        column: x => x.table_session_id,
                        principalSchema: "ops",
                        principalTable: "table_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_reservation_order_conversions_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_reservation_order_conversions_actor_user_id",
                schema: "ops",
                table: "reservation_order_conversions",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_reservation_order_conversions_consent_id",
                schema: "ops",
                table: "reservation_order_conversions",
                column: "consent_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_reservation_order_conversions_order_id",
                schema: "ops",
                table: "reservation_order_conversions",
                column: "order_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_reservation_order_conversions_reservation_id",
                schema: "ops",
                table: "reservation_order_conversions",
                column: "reservation_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_reservation_order_conversions_table_session_id",
                schema: "ops",
                table: "reservation_order_conversions",
                column: "table_session_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "reservation_order_conversions",
                schema: "ops");
        }
    }
}
