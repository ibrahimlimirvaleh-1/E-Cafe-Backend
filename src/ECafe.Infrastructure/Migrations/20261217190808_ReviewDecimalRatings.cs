using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReviewDecimalRatings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(
                name: "Rating",
                schema: "review",
                table: "reviews",
                type: "numeric",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddCheckConstraint(
                name: "review_rating_increment",
                schema: "review",
                table: "reviews",
                sql: "\"Rating\" = trunc(\"Rating\", 1)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Onluq rəyi tam ədədə səssiz çevirmir; migration transaction-ında yoxlama və ALTER eyni kilidi saxlayır.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                  LOCK TABLE review.reviews IN ACCESS EXCLUSIVE MODE;
                  IF EXISTS (SELECT 1 FROM review.reviews
                    WHERE "Rating" <> trunc("Rating")
                       OR "Rating" < -2147483648 OR "Rating" > 2147483647) THEN
                    RAISE EXCEPTION 'Review rollback requires a reviewed data-preservation plan for decimal ratings';
                  END IF;
                END $$;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "review_rating_increment",
                schema: "review",
                table: "reviews");

            migrationBuilder.AlterColumn<int>(
                name: "Rating",
                schema: "review",
                table: "reviews",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric");
        }
    }
}
