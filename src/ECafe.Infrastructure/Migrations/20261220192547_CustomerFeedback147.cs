using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CustomerFeedback147 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "feedback");

            migrationBuilder.CreateTable(
                name: "threads",
                schema: "feedback",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CustomerUserId = table.Column<int>(type: "integer", nullable: false),
                    Destination = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    RestaurantId = table.Column<int>(type: "integer", nullable: true),
                    ReservationId = table.Column<int>(type: "integer", nullable: true),
                    OrderId = table.Column<int>(type: "integer", nullable: true),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    LastSequence = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_threads", x => x.Id);
                    table.CheckConstraint("ck_feedback_destination", "(\"Destination\" = 'support' AND \"RestaurantId\" IS NULL) OR (\"Destination\" = 'restaurant' AND \"RestaurantId\" IS NOT NULL)");
                    table.CheckConstraint("ck_feedback_record", " \"ReservationId\" IS NULL OR \"OrderId\" IS NULL ");
                    table.CheckConstraint("ck_feedback_status", " \"Status\" IN ('new','active','resolved') ");
                    table.CheckConstraint("ck_feedback_version", " \"Version\" > 0 AND \"LastSequence\" > 0 ");
                    table.ForeignKey(
                        name: "FK_threads_orders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "ops",
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_threads_reservations_ReservationId",
                        column: x => x.ReservationId,
                        principalSchema: "ops",
                        principalTable: "reservations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_threads_restaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalSchema: "core",
                        principalTable: "restaurants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_threads_users_CustomerUserId",
                        column: x => x.CustomerUserId,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "entries",
                schema: "feedback",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ThreadId = table.Column<int>(type: "integer", nullable: false),
                    Sequence = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ActorUserId = table.Column<int>(type: "integer", nullable: false),
                    AuthorKind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Body = table.Column<string>(type: "text", nullable: false),
                    ImageFileId = table.Column<int>(type: "integer", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_entries", x => x.Id);
                    table.CheckConstraint("ck_feedback_author", " \"AuthorKind\" IN ('customer','manager','support') ");
                    table.CheckConstraint("ck_feedback_body", " length(btrim(\"Body\")) > 0 AND \"Sequence\" > 0 ");
                    table.CheckConstraint("ck_feedback_entry_kind", " \"Kind\" IN ('message','resolution','reopen') ");
                    table.ForeignKey(
                        name: "FK_entries_files_ImageFileId",
                        column: x => x.ImageFileId,
                        principalSchema: "common",
                        principalTable: "files",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_entries_threads_ThreadId",
                        column: x => x.ThreadId,
                        principalSchema: "feedback",
                        principalTable: "threads",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_entries_users_ActorUserId",
                        column: x => x.ActorUserId,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reads",
                schema: "feedback",
                columns: table => new
                {
                    ThreadId = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    Audience = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    LastReadSequence = table.Column<int>(type: "integer", nullable: false),
                    ReadAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reads", x => new { x.ThreadId, x.UserId, x.Audience });
                    table.ForeignKey(
                        name: "FK_reads_threads_ThreadId",
                        column: x => x.ThreadId,
                        principalSchema: "feedback",
                        principalTable: "threads",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_reads_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "operations",
                schema: "feedback",
                columns: table => new
                {
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    Scope = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ScopeRestaurantId = table.Column<int>(type: "integer", nullable: true),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ThreadId = table.Column<int>(type: "integer", nullable: false),
                    EntryId = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    AppliedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_operations", x => new { x.UserId, x.RequestId });
                    table.ForeignKey(
                        name: "FK_operations_entries_EntryId",
                        column: x => x.EntryId,
                        principalSchema: "feedback",
                        principalTable: "entries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_operations_restaurants_ScopeRestaurantId",
                        column: x => x.ScopeRestaurantId,
                        principalSchema: "core",
                        principalTable: "restaurants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_operations_threads_ThreadId",
                        column: x => x.ThreadId,
                        principalSchema: "feedback",
                        principalTable: "threads",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_operations_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "auth",
                table: "permissions",
                columns: new[] { "id", "CreatedAt", "CreatedBy", "DeletedAt", "DeletedBy", "IsDeleted", "name", "UpdatedAt", "UpdatedBy" },
                values: new object[,]
                {
                    { 34, new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "", null, null, false, "Restoranın məxfi müştəri müraciətlərini idarə etmək", null, null },
                    { 35, new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "", null, null, false, "ECafe dəstəyini və restoran müraciətlərinə nəzarət baxışını idarə etmək", null, null }
                });

            migrationBuilder.InsertData(
                schema: "auth",
                table: "role_permisions",
                columns: new[] { "permission_id", "role_id", "CreatedAt", "CreatedBy", "DeletedAt", "DeletedBy", "Id", "IsDeleted", "UpdatedAt", "UpdatedBy" },
                values: new object[,]
                {
                    { 35, 1, new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "", null, null, 0, false, null, null },
                    { 34, 3, new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "", null, null, 0, false, null, null }
                });

            migrationBuilder.CreateIndex(
                name: "IX_entries_ActorUserId",
                schema: "feedback",
                table: "entries",
                column: "ActorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_entries_ImageFileId",
                schema: "feedback",
                table: "entries",
                column: "ImageFileId");

            migrationBuilder.CreateIndex(
                name: "IX_entries_ThreadId_Sequence",
                schema: "feedback",
                table: "entries",
                columns: new[] { "ThreadId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_operations_EntryId",
                schema: "feedback",
                table: "operations",
                column: "EntryId");

            migrationBuilder.CreateIndex(
                name: "IX_operations_ScopeRestaurantId",
                schema: "feedback",
                table: "operations",
                column: "ScopeRestaurantId");

            migrationBuilder.CreateIndex(
                name: "IX_operations_ThreadId",
                schema: "feedback",
                table: "operations",
                column: "ThreadId");

            migrationBuilder.CreateIndex(
                name: "IX_reads_UserId",
                schema: "feedback",
                table: "reads",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_threads_CustomerUserId_UpdatedAtUtc_Id",
                schema: "feedback",
                table: "threads",
                columns: new[] { "CustomerUserId", "UpdatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_threads_Destination_RestaurantId_UpdatedAtUtc_Id",
                schema: "feedback",
                table: "threads",
                columns: new[] { "Destination", "RestaurantId", "UpdatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_threads_OrderId",
                schema: "feedback",
                table: "threads",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_threads_ReservationId",
                schema: "feedback",
                table: "threads",
                column: "ReservationId");

            migrationBuilder.CreateIndex(
                name: "IX_threads_RestaurantId",
                schema: "feedback",
                table: "threads",
                column: "RestaurantId");

            migrationBuilder.Sql("""
                CREATE FUNCTION feedback.reject_history_change() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'Feedback history is immutable.' USING ERRCODE = '23514';
                END;
                $$;
                CREATE TRIGGER feedback_entry_immutable BEFORE UPDATE OR DELETE ON feedback.entries
                    FOR EACH ROW EXECUTE FUNCTION feedback.reject_history_change();
                CREATE TRIGGER feedback_operation_immutable BEFORE UPDATE OR DELETE ON feedback.operations
                    FOR EACH ROW EXECUTE FUNCTION feedback.reject_history_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM feedback.threads) OR EXISTS (SELECT 1 FROM feedback.entries)
                        OR EXISTS (SELECT 1 FROM feedback.operations) THEN
                        RAISE EXCEPTION 'Refusing to remove populated feedback history.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "operations",
                schema: "feedback");

            migrationBuilder.DropTable(
                name: "reads",
                schema: "feedback");

            migrationBuilder.DropTable(
                name: "entries",
                schema: "feedback");

            migrationBuilder.DropTable(
                name: "threads",
                schema: "feedback");

            migrationBuilder.Sql("DROP FUNCTION feedback.reject_history_change();");

            migrationBuilder.DeleteData(
                schema: "auth",
                table: "role_permisions",
                keyColumns: new[] { "permission_id", "role_id" },
                keyValues: new object[] { 35, 1 });

            migrationBuilder.DeleteData(
                schema: "auth",
                table: "role_permisions",
                keyColumns: new[] { "permission_id", "role_id" },
                keyValues: new object[] { 34, 3 });

            migrationBuilder.DeleteData(
                schema: "auth",
                table: "permissions",
                keyColumn: "id",
                keyValue: 34);

            migrationBuilder.DeleteData(
                schema: "auth",
                table: "permissions",
                keyColumn: "id",
                keyValue: 35);
        }
    }
}
