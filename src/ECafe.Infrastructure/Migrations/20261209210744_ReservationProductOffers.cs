using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReservationProductOffers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "reservation_product_offers",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    reservation_id = table.Column<int>(type: "integer", nullable: false),
                    selection_revision_id = table.Column<int>(type: "integer", nullable: false),
                    selection_revision = table.Column<long>(type: "bigint", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    terms_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    actor_user_id = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    total = table.Column<decimal>(type: "numeric(28,2)", precision: 28, scale: 2, nullable: false),
                    initial_included_total = table.Column<decimal>(type: "numeric(28,2)", precision: 28, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reservation_product_offers", x => x.id);
                    table.CheckConstraint("ck_product_offer_revision", "revision > 0 AND selection_revision > 0");
                    table.CheckConstraint("ck_product_offer_totals", "total >= 0 AND initial_included_total >= 0");
                    table.ForeignKey(
                        name: "FK_reservation_product_offers_reservation_selection_revisions_~",
                        column: x => x.selection_revision_id,
                        principalSchema: "ops",
                        principalTable: "reservation_selection_revisions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_reservation_product_offers_reservations_reservation_id",
                        column: x => x.reservation_id,
                        principalSchema: "ops",
                        principalTable: "reservations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_reservation_product_offers_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reservation_product_consents",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    reservation_id = table.Column<int>(type: "integer", nullable: false),
                    offer_id = table.Column<int>(type: "integer", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    actor_user_id = table.Column<int>(type: "integer", nullable: false),
                    accepted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reservation_product_consents", x => x.id);
                    table.ForeignKey(
                        name: "FK_reservation_product_consents_reservation_product_offers_off~",
                        column: x => x.offer_id,
                        principalSchema: "ops",
                        principalTable: "reservation_product_offers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_reservation_product_consents_reservations_reservation_id",
                        column: x => x.reservation_id,
                        principalSchema: "ops",
                        principalTable: "reservations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_reservation_product_consents_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reservation_product_offer_lines",
                schema: "ops",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    offer_id = table.Column<int>(type: "integer", nullable: false),
                    item_id = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    current_name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    initial_unit_price = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    current_unit_price = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    availability = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    excluded_by_customer = table.Column<bool>(type: "boolean", nullable: false),
                    included = table.Column<bool>(type: "boolean", nullable: false),
                    catalog_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reservation_product_offer_lines", x => x.id);
                    table.CheckConstraint("ck_product_offer_availability", "availability IN ('available', 'unavailable', 'notOnSale')");
                    table.CheckConstraint("ck_product_offer_line_included", "NOT included OR (availability = 'available' AND NOT excluded_by_customer AND current_unit_price IS NOT NULL AND current_name IS NOT NULL)");
                    table.CheckConstraint("ck_product_offer_line_price", "initial_unit_price >= 0 AND (current_unit_price IS NULL OR current_unit_price >= 0)");
                    table.CheckConstraint("ck_product_offer_line_quantity", "item_id > 0 AND quantity > 0");
                    table.ForeignKey(
                        name: "FK_reservation_product_offer_lines_reservation_product_offers_~",
                        column: x => x.offer_id,
                        principalSchema: "ops",
                        principalTable: "reservation_product_offers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_reservation_product_consents_actor_user_id",
                schema: "ops",
                table: "reservation_product_consents",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_reservation_product_consents_offer_id",
                schema: "ops",
                table: "reservation_product_consents",
                column: "offer_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_reservation_product_consents_reservation_id_request_id",
                schema: "ops",
                table: "reservation_product_consents",
                columns: new[] { "reservation_id", "request_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_reservation_product_offer_lines_offer_id_item_id",
                schema: "ops",
                table: "reservation_product_offer_lines",
                columns: new[] { "offer_id", "item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_reservation_product_offers_actor_user_id",
                schema: "ops",
                table: "reservation_product_offers",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_reservation_product_offers_reservation_id_request_id",
                schema: "ops",
                table: "reservation_product_offers",
                columns: new[] { "reservation_id", "request_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_reservation_product_offers_reservation_id_revision",
                schema: "ops",
                table: "reservation_product_offers",
                columns: new[] { "reservation_id", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_reservation_product_offers_selection_revision_id",
                schema: "ops",
                table: "reservation_product_offers",
                column: "selection_revision_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "reservation_product_consents",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "reservation_product_offer_lines",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "reservation_product_offers",
                schema: "ops");
        }
    }
}
