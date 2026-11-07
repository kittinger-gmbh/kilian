using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kilian.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBookingLineVendor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "VendorId",
                table: "InventoryBookingLines",
                type: "uniqueidentifier",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "VendorId",
                table: "InventoryBookingLines");
        }
    }
}
