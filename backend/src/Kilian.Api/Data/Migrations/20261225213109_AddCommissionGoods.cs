using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kilian.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCommissionGoods : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ProceedsAccounts_AccountNumber",
                table: "ProceedsAccounts");

            migrationBuilder.AlterColumn<Guid>(
                name: "TaxRateId",
                table: "RegisterSaleLines",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AlterColumn<decimal>(
                name: "TaxRate",
                table: "RegisterSaleLines",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(5,2)",
                oldPrecision: 5,
                oldScale: 2);

            migrationBuilder.AlterColumn<Guid>(
                name: "ProceedsAccountId",
                table: "Categories",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AlterColumn<decimal>(
                name: "SellingPrice",
                table: "Articles",
                type: "decimal(7,2)",
                precision: 7,
                scale: 2,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(7,2)",
                oldPrecision: 7,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "BuyingPrice",
                table: "Articles",
                type: "decimal(7,2)",
                precision: 7,
                scale: 2,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(7,2)",
                oldPrecision: 7,
                oldScale: 2);

            migrationBuilder.InsertData(
                table: "Categories",
                columns: new[] { "Id", "IsActive", "Name", "ParentId", "ProceedsAccountId" },
                values: new object[] { new Guid("00000000-0000-7000-8000-000000000101"), true, "Kommissionsware", null, null });

            // One Created history entry for the seeded category, written by "System" (HistoryEntries.Id is an identity column). It has no
            // account field, because the category has none.
            migrationBuilder.InsertData(
                table: "HistoryEntries",
                columns: new[] { "EntityType", "EntityId", "Event", "OccurredAt", "ActorId", "ActorName", "Changes" },
                values: new object[] { 3, new Guid("00000000-0000-7000-8000-000000000101"), 0, new DateTimeOffset(2026, 12, 25, 0, 0, 0, TimeSpan.Zero), "system", "System", "[{\"field\":\"name\",\"old\":null,\"new\":\"Kommissionsware\"},{\"field\":\"noCustomerDiscount\",\"old\":null,\"new\":false},{\"field\":\"isActive\",\"old\":null,\"new\":true}]" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegisterSaleLines_TaxRate",
                table: "RegisterSaleLines",
                sql: "([TaxRate] IS NULL AND [TaxRateId] IS NULL) OR ([TaxRate] IS NOT NULL AND [TaxRateId] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProceedsAccounts_AccountNumber",
                table: "ProceedsAccounts",
                sql: "([AccountNumber] BETWEEN 2000 AND 2999 AND [TaxRateId] IS NULL) OR ([AccountNumber] BETWEEN 3000 AND 3999 AND [TaxRateId] IS NULL) OR ([AccountNumber] BETWEEN 4000 AND 4999 AND [TaxRateId] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Categories_Account",
                table: "Categories",
                sql: "([Id] = '00000000-0000-7000-8000-000000000101' AND [ProceedsAccountId] IS NULL) OR ([Id] <> '00000000-0000-7000-8000-000000000101' AND [ProceedsAccountId] IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RegisterSaleLines_TaxRate",
                table: "RegisterSaleLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ProceedsAccounts_AccountNumber",
                table: "ProceedsAccounts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Categories_Account",
                table: "Categories");

            migrationBuilder.Sql("DELETE FROM HistoryEntries WHERE EntityType = 3 AND EntityId = '00000000-0000-7000-8000-000000000101'");

            // Rolling back fails, and changes nothing, while a commission subcategory or a Verrechnungskonto exists: the old schema cannot
            // hold them. A price that is missing where neither exists would be written as 0 by the column changes below.
            migrationBuilder.DeleteData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-7000-8000-000000000101"));

            migrationBuilder.AlterColumn<Guid>(
                name: "TaxRateId",
                table: "RegisterSaleLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "TaxRate",
                table: "RegisterSaleLines",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(5,2)",
                oldPrecision: 5,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "ProceedsAccountId",
                table: "Categories",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "SellingPrice",
                table: "Articles",
                type: "decimal(7,2)",
                precision: 7,
                scale: 2,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(7,2)",
                oldPrecision: 7,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "BuyingPrice",
                table: "Articles",
                type: "decimal(7,2)",
                precision: 7,
                scale: 2,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(7,2)",
                oldPrecision: 7,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProceedsAccounts_AccountNumber",
                table: "ProceedsAccounts",
                sql: "([AccountNumber] BETWEEN 2000 AND 2999 AND [TaxRateId] IS NULL) OR ([AccountNumber] BETWEEN 4000 AND 4999 AND [TaxRateId] IS NOT NULL)");
        }
    }
}
