using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddWaiterOrderPreparationRoute : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "uses_waiter_preparation",
                schema: "ops",
                table: "orders",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM ops.orders WHERE uses_waiter_preparation) THEN
                        RAISE EXCEPTION 'Waiter preparation history exists; preserve it before rolling back.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropColumn(
                name: "uses_waiter_preparation",
                schema: "ops",
                table: "orders");
        }
    }
}
