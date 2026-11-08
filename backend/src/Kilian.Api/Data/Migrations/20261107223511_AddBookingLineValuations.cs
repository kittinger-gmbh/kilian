using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kilian.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBookingLineValuations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Eans",
                table: "InventoryBookingLines",
                type: "varchar(279)",
                unicode: false,
                maxLength: 279,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "InventoryBookingLineValuations",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ArticleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false),
                    UnitValue = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: false),
                    IsAdjusted = table.Column<bool>(type: "bit", nullable: false),
                    Counted = table.Column<decimal>(type: "decimal(9,3)", precision: 9, scale: 3, nullable: false),
                    CountedValue = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryBookingLineValuations", x => new { x.RunId, x.ArticleId, x.Position });
                    table.ForeignKey(
                        name: "FK_InventoryBookingLineValuations_InventoryBookingLines_RunId_ArticleId",
                        columns: x => new { x.RunId, x.ArticleId },
                        principalTable: "InventoryBookingLines",
                        principalColumns: new[] { "RunId", "ArticleId" },
                        onDelete: ReferentialAction.Cascade);
                });

            // Booked lines written before this migration get one group from their row values (EANs stay empty).
            migrationBuilder.Sql(
                """
                INSERT INTO InventoryBookingLineValuations (RunId, ArticleId, Position, IsAdjusted, UnitValue, Counted, CountedValue)
                SELECT RunId, ArticleId, 0, 0, UnitValue, Counted, CountedValue FROM InventoryBookingLines WHERE Counted > 0
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InventoryBookingLineValuations");

            migrationBuilder.DropColumn(
                name: "Eans",
                table: "InventoryBookingLines");
        }
    }
}
