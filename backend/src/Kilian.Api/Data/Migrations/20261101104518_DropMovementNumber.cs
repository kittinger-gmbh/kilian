using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kilian.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropMovementNumber : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StockMovements_Number",
                table: "StockMovements");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_Status_FinalizedAt_Number",
                table: "StockMovements");

            migrationBuilder.DropColumn(
                name: "Number",
                table: "StockMovements");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_Status_FinalizedAt_Id",
                table: "StockMovements",
                columns: new[] { "Status", "FinalizedAt", "Id" },
                descending: new[] { false, true, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StockMovements_Status_FinalizedAt_Id",
                table: "StockMovements");

            migrationBuilder.AddColumn<int>(
                name: "Number",
                table: "StockMovements",
                type: "int",
                nullable: false,
                defaultValue: 0)
                .Annotation("SqlServer:Identity", "1, 1");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_Number",
                table: "StockMovements",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_Status_FinalizedAt_Number",
                table: "StockMovements",
                columns: new[] { "Status", "FinalizedAt", "Number" },
                descending: new[] { false, true, true });
        }
    }
}
