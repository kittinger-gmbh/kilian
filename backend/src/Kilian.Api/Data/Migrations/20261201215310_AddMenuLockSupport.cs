using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kilian.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddMenuLockSupport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MenuLockSupport",
                table: "CardTerminals",
                type: "varchar(12)",
                nullable: false,
                defaultValue: "unknown");

            // Backfill (research R17): an active lock proves support; a firmware or model refusal proves its absence and is not an error any
            // more; everything else stays unproven until an Admin retries. The statements run in this order: the error is cleared last.
            migrationBuilder.Sql(
                """
                UPDATE CardTerminals SET MenuLockSupport = 'supported' WHERE MenuLockActive = 1;
                UPDATE CardTerminals SET MenuLockSupport = 'unsupported'
                    WHERE MenuLockActive = 0 AND MenuLockError IN ('unsupportedFirmware', 'unsupportedModel');
                UPDATE CardTerminals SET MenuLockError = NULL WHERE MenuLockSupport = 'unsupported';
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_CardTerminals_MenuLockSupport",
                table: "CardTerminals",
                sql: "[MenuLockSupport] IN ('supported', 'unsupported', 'unknown')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CardTerminals_MenuLockSupport",
                table: "CardTerminals");

            migrationBuilder.DropColumn(
                name: "MenuLockSupport",
                table: "CardTerminals");
        }
    }
}
