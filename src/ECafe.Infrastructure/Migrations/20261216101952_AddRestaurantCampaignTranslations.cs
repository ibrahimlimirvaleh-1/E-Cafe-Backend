using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ECafe.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRestaurantCampaignTranslations : Migration
    {
        /// <summary>Kampaniyanın dil sətirlərini yaradır və mövcud əsas AZ mətnini dəyişmədən yeni əlaqə cədvəlinə köçürür.</summary>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "restaurant_campaign_translations",
                schema: "core",
                columns: table => new
                {
                    LanguageId = table.Column<int>(type: "integer", nullable: false),
                    RestaurantCampaignId = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Body = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: true),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_restaurant_campaign_translations", x => new { x.RestaurantCampaignId, x.LanguageId });
                    table.ForeignKey(
                        name: "FK_restaurant_campaign_translations_languages_LanguageId",
                        column: x => x.LanguageId,
                        principalSchema: "core",
                        principalTable: "languages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_restaurant_campaign_translations_restaurant_campaigns_Resta~",
                        column: x => x.RestaurantCampaignId,
                        principalSchema: "core",
                        principalTable: "restaurant_campaigns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_restaurant_campaign_translations_LanguageId",
                schema: "core",
                table: "restaurant_campaign_translations",
                column: "LanguageId");

            migrationBuilder.Sql("""
                INSERT INTO core.restaurant_campaign_translations
                    ("RestaurantCampaignId", "LanguageId", "Title", "Body", "Revision")
                SELECT campaign."Id", language."Id", campaign."Title", campaign."Body", 1
                FROM core.restaurant_campaigns AS campaign
                CROSS JOIN core.languages AS language
                WHERE language."Code" = 'az';
                """);
        }

        /// <summary>Yalnız əlavə dil cədvəlini geri alır; kampaniyanın əsas mətn və yayım məlumatlarını dəyişmir.</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "restaurant_campaign_translations",
                schema: "core");
        }
    }
}
