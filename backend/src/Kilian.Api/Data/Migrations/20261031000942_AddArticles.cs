using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kilian.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddArticles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence<int>(
                name: "CustomEanNumbers",
                startValue: 0L,
                minValue: 0L,
                maxValue: 99999L);

            // EF cannot express NO CACHE; SQL Server would otherwise cache values and skip numbers after a restart.
            migrationBuilder.Sql("ALTER SEQUENCE [CustomEanNumbers] NO CACHE;");

            migrationBuilder.CreateTable(
                name: "Articles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ArticleNumber = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CI_AS"),
                    VendorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BuyingPrice = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: false),
                    SellingPrice = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Articles", x => x.Id);
                    table.CheckConstraint("CK_Articles_BuyingPrice", "[BuyingPrice] > 0 AND [BuyingPrice] <= 99999.99");
                    table.CheckConstraint("CK_Articles_SellingPrice", "[SellingPrice] > 0 AND [SellingPrice] <= 99999.99");
                    table.ForeignKey(
                        name: "FK_Articles_Categories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "Categories",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Articles_Vendors_VendorId",
                        column: x => x.VendorId,
                        principalTable: "Vendors",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ArticleEans",
                columns: table => new
                {
                    Ean = table.Column<string>(type: "varchar(13)", unicode: false, maxLength: 13, nullable: false),
                    ArticleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IsCustom = table.Column<bool>(type: "bit", nullable: false, computedColumnSql: "CASE WHEN LEN([Ean]) = 13 AND LEFT([Ean], 7) = '2100000' THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END", stored: true),
                    CustomSlot = table.Column<string>(type: "varchar(13)", unicode: false, maxLength: 13, nullable: false, computedColumnSql: "CASE WHEN LEN([Ean]) = 13 AND LEFT([Ean], 7) = '2100000' THEN CAST('' AS varchar(13)) ELSE [Ean] END", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ArticleEans", x => x.Ean);
                    table.CheckConstraint("CK_ArticleEans_Ean", "[Ean] NOT LIKE '%[^0-9]%' AND LEN([Ean]) IN (8, 13)");
                    table.ForeignKey(
                        name: "FK_ArticleEans_Articles_ArticleId",
                        column: x => x.ArticleId,
                        principalTable: "Articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ArticleEans_ArticleId",
                table: "ArticleEans",
                column: "ArticleId");

            migrationBuilder.CreateIndex(
                name: "UX_ArticleEans_OneCustom",
                table: "ArticleEans",
                columns: new[] { "ArticleId", "CustomSlot" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Articles_ArticleNumber",
                table: "Articles",
                column: "ArticleNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Articles_CategoryId_IsActive",
                table: "Articles",
                columns: new[] { "CategoryId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_Articles_Name_ArticleNumber",
                table: "Articles",
                columns: new[] { "Name", "ArticleNumber" })
                .Annotation("SqlServer:Include", new[] { "VendorId", "CategoryId", "BuyingPrice", "SellingPrice", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_Articles_VendorId_IsActive",
                table: "Articles",
                columns: new[] { "VendorId", "IsActive" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ArticleEans");

            migrationBuilder.DropTable(
                name: "Articles");

            migrationBuilder.DropSequence(
                name: "CustomEanNumbers");
        }
    }
}
