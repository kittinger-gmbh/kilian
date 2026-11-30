using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kilian.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPointOfSale : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ProceedsAccounts_AccountNumber",
                table: "ProceedsAccounts");

            migrationBuilder.AlterColumn<Guid>(
                name: "TaxRateId",
                table: "ProceedsAccounts",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.CreateTable(
                name: "Registers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_CI_AS"),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    NameKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, computedColumnSql: "UPPER([Name])", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Registers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Registers_ProceedsAccounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "ProceedsAccounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Registers_StockLocations_LocationId",
                        column: x => x.LocationId,
                        principalTable: "StockLocations",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "RegisterDays",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RegisterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    OpenedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    OpeningBalance = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegisterDays", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RegisterDays_Registers_RegisterId",
                        column: x => x.RegisterId,
                        principalTable: "Registers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "RegisterDayClosings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DayId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RegisterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Counted = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    Expected = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    LastNumber = table.Column<int>(type: "int", nullable: false),
                    Figures = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ClosedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClosedByName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    ReopenedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ReopenedById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReopenedByName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegisterDayClosings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RegisterDayClosings_RegisterDays_DayId",
                        column: x => x.DayId,
                        principalTable: "RegisterDays",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_RegisterDayClosings_Registers_RegisterId",
                        column: x => x.RegisterId,
                        principalTable: "Registers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "RegisterStates",
                columns: table => new
                {
                    RegisterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Balance = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    LastNumber = table.Column<int>(type: "int", nullable: false),
                    TurnoverTotal = table.Column<decimal>(type: "decimal(11,2)", precision: 11, scale: 2, nullable: false),
                    OpenDayId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegisterStates", x => x.RegisterId);
                    table.CheckConstraint("CK_RegisterStates_Balance", "[Balance] >= 0");
                    table.ForeignKey(
                        name: "FK_RegisterStates_RegisterDays_OpenDayId",
                        column: x => x.OpenDayId,
                        principalTable: "RegisterDays",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_RegisterStates_Registers_RegisterId",
                        column: x => x.RegisterId,
                        principalTable: "Registers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RegisterTransactions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RegisterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<byte>(type: "tinyint", nullable: false),
                    DayId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RecordedByName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    BalanceAfter = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    Subtotal = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: true),
                    DiscountKind = table.Column<byte>(type: "tinyint", nullable: true),
                    DiscountValue = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: true),
                    DiscountAmount = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: true),
                    Total = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: true),
                    PaymentMethod = table.Column<byte>(type: "tinyint", nullable: true),
                    Given = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: true),
                    Change = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: true),
                    TurnoverAfter = table.Column<decimal>(type: "decimal(11,2)", precision: 11, scale: 2, nullable: true),
                    CancelsTransactionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    StockMovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegisterTransactions", x => x.Id);
                    table.CheckConstraint("CK_RegisterTransactions_Amount", "[Amount] <> 0 OR ([Kind] IN (1, 2) AND [Total] = 0)");
                    table.CheckConstraint("CK_RegisterTransactions_AmountSign", "([Kind] <> 3 OR [Amount] > 0) AND ([Kind] <> 4 OR [Amount] < 0)");
                    table.CheckConstraint("CK_RegisterTransactions_BalanceAfter", "[BalanceAfter] >= 0");
                    table.CheckConstraint("CK_RegisterTransactions_Cancels", "([Kind] = 2 AND [CancelsTransactionId] IS NOT NULL) OR ([Kind] <> 2 AND [CancelsTransactionId] IS NULL)");
                    table.CheckConstraint("CK_RegisterTransactions_Kind", "[Kind] BETWEEN 1 AND 4");
                    table.CheckConstraint("CK_RegisterTransactions_PaymentOnlyOnSales", "[Kind] = 1 OR ([PaymentMethod] IS NULL AND [Given] IS NULL AND [Change] IS NULL)");
                    table.CheckConstraint("CK_RegisterTransactions_SaleColumns", "([Kind] IN (1, 2) AND [Subtotal] IS NOT NULL AND [Total] IS NOT NULL AND [Total] = [Amount] AND [TurnoverAfter] IS NOT NULL AND [Reason] IS NULL) OR ([Kind] IN (3, 4) AND [Reason] IS NOT NULL AND [Subtotal] IS NULL AND [DiscountKind] IS NULL AND [DiscountValue] IS NULL AND [DiscountAmount] IS NULL AND [Total] IS NULL AND [PaymentMethod] IS NULL AND [Given] IS NULL AND [Change] IS NULL AND [TurnoverAfter] IS NULL AND [CancelsTransactionId] IS NULL AND [StockMovementId] IS NULL)");
                    table.ForeignKey(
                        name: "FK_RegisterTransactions_RegisterDays_DayId",
                        column: x => x.DayId,
                        principalTable: "RegisterDays",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_RegisterTransactions_RegisterTransactions_CancelsTransactionId",
                        column: x => x.CancelsTransactionId,
                        principalTable: "RegisterTransactions",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_RegisterTransactions_Registers_RegisterId",
                        column: x => x.RegisterId,
                        principalTable: "Registers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_RegisterTransactions_StockMovements_StockMovementId",
                        column: x => x.StockMovementId,
                        principalTable: "StockMovements",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "RegisterSaleLines",
                columns: table => new
                {
                    TransactionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Position = table.Column<short>(type: "smallint", nullable: false),
                    ArticleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ArticleName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Ean = table.Column<string>(type: "char(13)", nullable: true),
                    Count = table.Column<decimal>(type: "decimal(5,1)", precision: 5, scale: 1, nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    LineDiscount = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    DistributedDiscount = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    LineTotal = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    TaxRate = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    TaxRateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegisterSaleLines", x => new { x.TransactionId, x.Position });
                    table.CheckConstraint("CK_RegisterSaleLines_Count", "[Count] <> 0");
                    table.ForeignKey(
                        name: "FK_RegisterSaleLines_Articles_ArticleId",
                        column: x => x.ArticleId,
                        principalTable: "Articles",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_RegisterSaleLines_ProceedsAccounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "ProceedsAccounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_RegisterSaleLines_RegisterTransactions_TransactionId",
                        column: x => x.TransactionId,
                        principalTable: "RegisterTransactions",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_RegisterSaleLines_TaxRates_TaxRateId",
                        column: x => x.TaxRateId,
                        principalTable: "TaxRates",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "RegisterSaleTaxTotals",
                columns: table => new
                {
                    TransactionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TaxRateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TaxRate = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    Gross = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    Net = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    Tax = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegisterSaleTaxTotals", x => new { x.TransactionId, x.TaxRateId });
                    table.ForeignKey(
                        name: "FK_RegisterSaleTaxTotals_RegisterTransactions_TransactionId",
                        column: x => x.TransactionId,
                        principalTable: "RegisterTransactions",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_RegisterSaleTaxTotals_TaxRates_TaxRateId",
                        column: x => x.TaxRateId,
                        principalTable: "TaxRates",
                        principalColumn: "Id");
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProceedsAccounts_AccountNumber",
                table: "ProceedsAccounts",
                sql: "([AccountNumber] BETWEEN 2000 AND 2999 AND [TaxRateId] IS NULL) OR ([AccountNumber] BETWEEN 4000 AND 4999 AND [TaxRateId] IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_RegisterDayClosings_DayId",
                table: "RegisterDayClosings",
                column: "DayId");

            migrationBuilder.CreateIndex(
                name: "IX_RegisterDayClosings_RegisterId_ClosedAt",
                table: "RegisterDayClosings",
                columns: new[] { "RegisterId", "ClosedAt" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_RegisterDays_RegisterId_Date",
                table: "RegisterDays",
                columns: new[] { "RegisterId", "Date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Registers_AccountId",
                table: "Registers",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_Registers_LocationId",
                table: "Registers",
                column: "LocationId");

            migrationBuilder.CreateIndex(
                name: "IX_Registers_NameKey",
                table: "Registers",
                column: "NameKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RegisterSaleLines_AccountId",
                table: "RegisterSaleLines",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_RegisterSaleLines_ArticleId",
                table: "RegisterSaleLines",
                column: "ArticleId");

            migrationBuilder.CreateIndex(
                name: "IX_RegisterSaleLines_TaxRateId",
                table: "RegisterSaleLines",
                column: "TaxRateId");

            migrationBuilder.CreateIndex(
                name: "IX_RegisterSaleTaxTotals_TaxRateId",
                table: "RegisterSaleTaxTotals",
                column: "TaxRateId");

            migrationBuilder.CreateIndex(
                name: "IX_RegisterStates_OpenDayId",
                table: "RegisterStates",
                column: "OpenDayId");

            migrationBuilder.CreateIndex(
                name: "IX_RegisterTransactions_CancelsTransactionId",
                table: "RegisterTransactions",
                column: "CancelsTransactionId",
                unique: true,
                filter: "[CancelsTransactionId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RegisterTransactions_DayId_Number",
                table: "RegisterTransactions",
                columns: new[] { "DayId", "Number" },
                descending: new[] { false, true })
                .Annotation("SqlServer:Include", new[] { "Kind", "Amount", "RecordedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_RegisterTransactions_RegisterId_Number",
                table: "RegisterTransactions",
                columns: new[] { "RegisterId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RegisterTransactions_StockMovementId",
                table: "RegisterTransactions",
                column: "StockMovementId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RegisterDayClosings");

            migrationBuilder.DropTable(
                name: "RegisterSaleLines");

            migrationBuilder.DropTable(
                name: "RegisterSaleTaxTotals");

            migrationBuilder.DropTable(
                name: "RegisterStates");

            migrationBuilder.DropTable(
                name: "RegisterTransactions");

            migrationBuilder.DropTable(
                name: "RegisterDays");

            migrationBuilder.DropTable(
                name: "Registers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ProceedsAccounts_AccountNumber",
                table: "ProceedsAccounts");

            migrationBuilder.AlterColumn<Guid>(
                name: "TaxRateId",
                table: "ProceedsAccounts",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProceedsAccounts_AccountNumber",
                table: "ProceedsAccounts",
                sql: "[AccountNumber] >= 4000 AND [AccountNumber] <= 4999");
        }
    }
}
