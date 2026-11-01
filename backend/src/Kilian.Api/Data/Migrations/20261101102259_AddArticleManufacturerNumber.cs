using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kilian.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddArticleManufacturerNumber : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ManufacturerNumber",
                table: "Articles",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true,
                collation: "Latin1_General_100_CI_AS");

            migrationBuilder.CreateIndex(
                name: "IX_Articles_VendorId_ManufacturerNumber",
                table: "Articles",
                columns: new[] { "VendorId", "ManufacturerNumber" },
                unique: true,
                filter: "[ManufacturerNumber] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Articles_VendorId_ManufacturerNumber",
                table: "Articles");

            migrationBuilder.DropColumn(
                name: "ManufacturerNumber",
                table: "Articles");
        }
    }
}
