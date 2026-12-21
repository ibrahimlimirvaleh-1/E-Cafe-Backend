using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTablePanoramas : Migration
    {
        /// <summary>Bağlı default, masa mediası, admin icazəsi və dəyişməz əməliyyat tarixçəsi üçün lokal schema yaradır.</summary>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "table_panorama_enabled",
                schema: "core",
                table: "restaurants",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "table_panorama_version",
                schema: "core",
                table: "restaurants",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "table_panorama_operations",
                schema: "ops",
                columns: table => new
                {
                    actor_user_id = table.Column<int>(type: "integer", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    restaurant_id = table.Column<int>(type: "integer", nullable: false),
                    table_id = table.Column<int>(type: "integer", nullable: true),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    body = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: true),
                    has_panorama = table.Column<bool>(type: "boolean", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_table_panorama_operations", x => new { x.actor_user_id, x.request_id });
                    table.ForeignKey(
                        name: "FK_table_panorama_operations_restaurants_restaurant_id",
                        column: x => x.restaurant_id,
                        principalSchema: "core",
                        principalTable: "restaurants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_table_panorama_operations_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "table_panoramas",
                schema: "ops",
                columns: table => new
                {
                    table_id = table.Column<int>(type: "integer", nullable: false),
                    file_id = table.Column<int>(type: "integer", nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false),
                    width = table.Column<int>(type: "integer", nullable: true),
                    height = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_table_panoramas", x => x.table_id);
                    table.CheckConstraint("ck_table_panorama_geometry", "(file_id IS NULL AND width IS NULL AND height IS NULL) OR (file_id IS NOT NULL AND width IS NOT NULL AND height IS NOT NULL AND height > 0 AND width = 2::bigint * height)");
                    table.CheckConstraint("ck_table_panorama_version", "version > 0");
                    table.ForeignKey(
                        name: "FK_table_panoramas_files_file_id",
                        column: x => x.file_id,
                        principalSchema: "common",
                        principalTable: "files",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_table_panoramas_tables_table_id",
                        column: x => x.table_id,
                        principalSchema: "ops",
                        principalTable: "tables",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "common",
                table: "file_types",
                columns: new[] { "id", "allowed_extensions", "allowed_mime_types", "code", "CreatedAt", "CreatedBy", "DeletedAt", "DeletedBy", "IsDeleted", "is_public", "max_size_mb", "name", "UpdatedAt", "UpdatedBy" },
                values: new object[] { 9, ".jpg,.jpeg,.png,.webp", "image/jpeg,image/png,image/webp", "table_panorama", new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "", null, null, false, false, 10, "Masanın 360 dərəcə panoraması", null, null });

            migrationBuilder.InsertData(
                schema: "auth",
                table: "permissions",
                columns: new[] { "id", "CreatedAt", "CreatedBy", "DeletedAt", "DeletedBy", "IsDeleted", "name", "UpdatedAt", "UpdatedBy" },
                values: new object[] { 36, new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "", null, null, false, "Masa panoramalarını idarə etmək", null, null });

            migrationBuilder.InsertData(
                schema: "auth",
                table: "role_permisions",
                columns: new[] { "permission_id", "role_id", "CreatedAt", "CreatedBy", "DeletedAt", "DeletedBy", "Id", "IsDeleted", "UpdatedAt", "UpdatedBy" },
                values: new object[] { 36, 1, new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "", null, null, 0, false, null, null });

            migrationBuilder.CreateIndex(
                name: "IX_table_panorama_operations_restaurant_id",
                schema: "ops",
                table: "table_panorama_operations",
                column: "restaurant_id");

            migrationBuilder.CreateIndex(
                name: "IX_table_panoramas_file_id",
                schema: "ops",
                table: "table_panoramas",
                column: "file_id",
                unique: true,
                filter: "file_id IS NOT NULL");
            migrationBuilder.Sql("""
                CREATE FUNCTION ops.reject_table_panorama_operation_change() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN RAISE EXCEPTION 'Table panorama operation history is immutable'; END $$;
                CREATE TRIGGER table_panorama_operations_immutable BEFORE UPDATE OR DELETE
                ON ops.table_panorama_operations FOR EACH ROW EXECUTE FUNCTION ops.reject_table_panorama_operation_change();
                """);
        }

        /// <summary>İstifadə edilmiş ayar/media/receipt varsa itirən rollback-i rədd edir; boş schema üçün geri dönüşü saxlayır.</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM ops.table_panoramas)
                OR EXISTS (SELECT 1 FROM ops.table_panorama_operations)
                OR EXISTS (SELECT 1 FROM core.restaurants WHERE table_panorama_enabled OR table_panorama_version <> 1)
                OR EXISTS (SELECT 1 FROM common.files WHERE file_type_id = 9)
                THEN RAISE EXCEPTION 'Table panorama data must be retained'; END IF;
                END $$;
                DROP FUNCTION ops.reject_table_panorama_operation_change() CASCADE;
                """);
            migrationBuilder.DropTable(
                name: "table_panorama_operations",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "table_panoramas",
                schema: "ops");

            migrationBuilder.DeleteData(
                schema: "common",
                table: "file_types",
                keyColumn: "id",
                keyValue: 9);

            migrationBuilder.DeleteData(
                schema: "auth",
                table: "role_permisions",
                keyColumns: new[] { "permission_id", "role_id" },
                keyValues: new object[] { 36, 1 });

            migrationBuilder.DeleteData(
                schema: "auth",
                table: "permissions",
                keyColumn: "id",
                keyValue: 36);

            migrationBuilder.DropColumn(
                name: "table_panorama_enabled",
                schema: "core",
                table: "restaurants");

            migrationBuilder.DropColumn(
                name: "table_panorama_version",
                schema: "core",
                table: "restaurants");
        }
    }
}
