using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kilian.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The range 2147391 is reserved for customer cards (FR-016). An article that already carries such an EAN cannot be migrated
            // silently: the maintainer must change or remove that EAN first.
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [ArticleEans] WHERE LEN([Ean]) = 13 AND LEFT([Ean], 7) = '2147391')
                    THROW 50001, 'Migration AddCustomers aborted: at least one article EAN starts with 2147391, the range reserved for customer cards. Change or remove these EANs and run the migration again.', 1;
                """);

            migrationBuilder.CreateSequence<int>(
                name: "CustomerCardCounter",
                startValue: 0L,
                minValue: 0L,
                maxValue: 99999L);

            migrationBuilder.CreateSequence<int>(
                name: "CustomerNumbers",
                minValue: 1L);

            // EF has no API for the cache option. Without NO CACHE a restart of SQL Server would skip numbers in blocks.
            migrationBuilder.Sql("ALTER SEQUENCE [CustomerCardCounter] NO CACHE;");
            migrationBuilder.Sql("ALTER SEQUENCE [CustomerNumbers] NO CACHE;");

            migrationBuilder.AddColumn<decimal>(
                name: "CustomerDiscountAmount",
                table: "RegisterTransactions",
                type: "decimal(9,2)",
                precision: 9,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerDiscountLevelName",
                table: "RegisterTransactions",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CustomerDiscountPercent",
                table: "RegisterTransactions",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CustomerId",
                table: "RegisterTransactions",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CustomerDiscountEligible",
                table: "RegisterSaleLines",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LineDiscountPercent",
                table: "RegisterSaleLines",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "LineDiscountSource",
                table: "RegisterSaleLines",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            // Existing lines with a discount were entered by the cashier; the CHECK constraints below need this first.
            migrationBuilder.Sql("UPDATE [RegisterSaleLines] SET [LineDiscountSource] = 1 WHERE [LineDiscount] > 0;");

            migrationBuilder.AddColumn<bool>(
                name: "NoCustomerDiscount",
                table: "Categories",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "CustomerCardNumbers",
                columns: table => new
                {
                    Ean = table.Column<string>(type: "char(13)", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Origin = table.Column<byte>(type: "tinyint", nullable: false),
                    IssuedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerCardNumbers", x => x.Ean);
                    table.CheckConstraint("CK_CustomerCardNumbers_Ean", "[Ean] LIKE '2147391[0-9][0-9][0-9][0-9][0-9][0-9]'");
                    table.CheckConstraint("CK_CustomerCardNumbers_Origin", "[Origin] BETWEEN 1 AND 2");
                });

            migrationBuilder.CreateTable(
                name: "DiscountLevels",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_CI_AS"),
                    Percent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    IsDefault = table.Column<bool>(type: "bit", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DiscountLevels", x => x.Id);
                    table.CheckConstraint("CK_DiscountLevels_Percent", "[Percent] BETWEEN 0 AND 100");
                });

            migrationBuilder.CreateTable(
                name: "Customers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    FirstName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true, collation: "Latin1_General_100_CI_AS"),
                    LastName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true, collation: "Latin1_General_100_CI_AS"),
                    Street = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true, collation: "Latin1_General_100_CI_AS"),
                    HouseNumber = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true, collation: "Latin1_General_100_CI_AS"),
                    Plz = table.Column<string>(type: "char(4)", nullable: true),
                    Place = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true, collation: "Latin1_General_100_CI_AS"),
                    Email = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: true, collation: "Latin1_General_100_CI_AS"),
                    Phone = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    DiscountLevelId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CardEan = table.Column<string>(type: "char(13)", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastSaleAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Customers", x => x.Id);
                    table.CheckConstraint("CK_Customers_Anonymised", "([Status] = 3 AND [FirstName] IS NULL AND [LastName] IS NULL AND [CardEan] IS NULL) OR ([Status] <> 3 AND [FirstName] IS NOT NULL AND [LastName] IS NOT NULL AND [CardEan] IS NOT NULL)");
                    table.CheckConstraint("CK_Customers_Plz", "[Plz] IS NULL OR [Plz] LIKE '[1-9][0-9][0-9][0-9]'");
                    table.CheckConstraint("CK_Customers_Status", "[Status] BETWEEN 1 AND 3");
                    table.ForeignKey(
                        name: "FK_Customers_DiscountLevels_DiscountLevelId",
                        column: x => x.DiscountLevelId,
                        principalTable: "DiscountLevels",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_RegisterTransactions_CustomerId_RecordedAt",
                table: "RegisterTransactions",
                columns: new[] { "CustomerId", "RecordedAt" },
                descending: new[] { false, true });

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegisterTransactions_CustomerKind",
                table: "RegisterTransactions",
                sql: "[CustomerId] IS NULL OR [Kind] IN (1, 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegisterTransactions_CustomerSnapshot",
                table: "RegisterTransactions",
                sql: "([CustomerId] IS NULL AND [CustomerDiscountLevelName] IS NULL AND [CustomerDiscountPercent] IS NULL AND [CustomerDiscountAmount] IS NULL) OR ([CustomerId] IS NOT NULL AND [CustomerDiscountLevelName] IS NOT NULL AND [CustomerDiscountPercent] IS NOT NULL AND [CustomerDiscountAmount] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegisterSaleLines_CustomerPercent",
                table: "RegisterSaleLines",
                sql: "[LineDiscountSource] <> 2 OR [LineDiscountPercent] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegisterSaleLines_DiscountSource",
                table: "RegisterSaleLines",
                sql: "[LineDiscountSource] BETWEEN 0 AND 2");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegisterSaleLines_NoDiscount",
                table: "RegisterSaleLines",
                sql: "[LineDiscountSource] <> 0 OR ([LineDiscount] = 0 AND [LineDiscountPercent] IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCardNumbers_CustomerId",
                table: "CustomerCardNumbers",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_DiscountLevelId",
                table: "Customers",
                column: "DiscountLevelId");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_Number",
                table: "Customers",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Customers_Plz",
                table: "Customers",
                column: "Plz");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_Status_CreatedAt",
                table: "Customers",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Customers_Status_LastName_FirstName",
                table: "Customers",
                columns: new[] { "Status", "LastName", "FirstName" });

            migrationBuilder.CreateIndex(
                name: "IX_Customers_Status_LastSaleAt",
                table: "Customers",
                columns: new[] { "Status", "LastSaleAt" });

            migrationBuilder.CreateIndex(
                name: "UX_Customers_CardEan",
                table: "Customers",
                column: "CardEan",
                unique: true,
                filter: "[CardEan] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_DiscountLevels_Name",
                table: "DiscountLevels",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_DiscountLevels_OneDefault",
                table: "DiscountLevels",
                column: "IsDefault",
                unique: true,
                filter: "[IsDefault] = 1");

            migrationBuilder.AddForeignKey(
                name: "FK_RegisterTransactions_Customers_CustomerId",
                table: "RegisterTransactions",
                column: "CustomerId",
                principalTable: "Customers",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_RegisterTransactions_Customers_CustomerId",
                table: "RegisterTransactions");

            migrationBuilder.DropTable(
                name: "CustomerCardNumbers");

            migrationBuilder.DropTable(
                name: "Customers");

            migrationBuilder.DropTable(
                name: "DiscountLevels");

            migrationBuilder.DropIndex(
                name: "IX_RegisterTransactions_CustomerId_RecordedAt",
                table: "RegisterTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RegisterTransactions_CustomerKind",
                table: "RegisterTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RegisterTransactions_CustomerSnapshot",
                table: "RegisterTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RegisterSaleLines_CustomerPercent",
                table: "RegisterSaleLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RegisterSaleLines_DiscountSource",
                table: "RegisterSaleLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RegisterSaleLines_NoDiscount",
                table: "RegisterSaleLines");

            migrationBuilder.DropColumn(
                name: "CustomerDiscountAmount",
                table: "RegisterTransactions");

            migrationBuilder.DropColumn(
                name: "CustomerDiscountLevelName",
                table: "RegisterTransactions");

            migrationBuilder.DropColumn(
                name: "CustomerDiscountPercent",
                table: "RegisterTransactions");

            migrationBuilder.DropColumn(
                name: "CustomerId",
                table: "RegisterTransactions");

            migrationBuilder.DropColumn(
                name: "CustomerDiscountEligible",
                table: "RegisterSaleLines");

            migrationBuilder.DropColumn(
                name: "LineDiscountPercent",
                table: "RegisterSaleLines");

            migrationBuilder.DropColumn(
                name: "LineDiscountSource",
                table: "RegisterSaleLines");

            migrationBuilder.DropColumn(
                name: "NoCustomerDiscount",
                table: "Categories");

            migrationBuilder.DropSequence(
                name: "CustomerCardCounter");

            migrationBuilder.DropSequence(
                name: "CustomerNumbers");
        }
    }
}
