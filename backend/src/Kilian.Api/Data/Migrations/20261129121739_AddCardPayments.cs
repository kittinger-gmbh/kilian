using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kilian.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCardPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RegisterTransactions_Amount",
                table: "RegisterTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RegisterTransactions_SaleColumns",
                table: "RegisterTransactions");

            migrationBuilder.AddColumn<decimal>(
                name: "CardAmount",
                table: "RegisterTransactions",
                type: "decimal(9,2)",
                precision: 9,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CardPaymentId",
                table: "RegisterTransactions",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CardRefundId",
                table: "RegisterTransactions",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CardTerminalId",
                table: "Registers",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CardTerminals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false, collation: "Latin1_General_100_CI_AS"),
                    ReaderId = table.Column<string>(type: "varchar(40)", nullable: false),
                    DeviceIdentifier = table.Column<string>(type: "varchar(64)", nullable: true),
                    DeviceModel = table.Column<string>(type: "varchar(20)", nullable: false),
                    MenuLockActive = table.Column<bool>(type: "bit", nullable: false),
                    MenuLockError = table.Column<string>(type: "varchar(30)", nullable: true),
                    PinVersion = table.Column<string>(type: "varchar(64)", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    NameKey = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false, computedColumnSql: "UPPER([Name])", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CardTerminals", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CardPayments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RegisterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TerminalId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TerminalName = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    SaleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DayId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SaleRequest = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Total = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    CashPart = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    Progress = table.Column<byte>(type: "tinyint", nullable: true),
                    CheckoutId = table.Column<string>(type: "varchar(64)", nullable: true),
                    ClientTransactionId = table.Column<string>(type: "varchar(64)", nullable: true),
                    SumUpTransactionId = table.Column<string>(type: "varchar(64)", nullable: true),
                    TransactionCode = table.Column<string>(type: "varchar(32)", nullable: true),
                    FailureCode = table.Column<string>(type: "varchar(30)", nullable: true),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Deadline = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    AbortRequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastCheckedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EndedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    StartedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StartedByName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    ResolvedById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ResolvedByName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CardPayments", x => x.Id);
                    table.CheckConstraint("CK_CardPayments_Amounts", "[Total] > 0 AND [CashPart] >= 0 AND [CashPart] < [Total] AND [Amount] = [Total] - [CashPart] AND [Amount] > 0");
                    table.CheckConstraint("CK_CardPayments_Progress", "[Progress] IS NULL OR [Progress] BETWEEN 1 AND 4");
                    table.CheckConstraint("CK_CardPayments_Status", "[Status] BETWEEN 1 AND 9");
                    table.ForeignKey(
                        name: "FK_CardPayments_CardTerminals_TerminalId",
                        column: x => x.TerminalId,
                        principalTable: "CardTerminals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_CardPayments_RegisterDays_DayId",
                        column: x => x.DayId,
                        principalTable: "RegisterDays",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CardPayments_Registers_RegisterId",
                        column: x => x.RegisterId,
                        principalTable: "Registers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "CardRefunds",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OriginalTransactionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CancellationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CardPaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    FailureCode = table.Column<string>(type: "varchar(30)", nullable: true),
                    RequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RequestedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestedByName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CardRefunds", x => x.Id);
                    table.CheckConstraint("CK_CardRefunds_Amount", "[Amount] > 0");
                    table.CheckConstraint("CK_CardRefunds_Status", "[Status] BETWEEN 1 AND 3");
                    table.ForeignKey(
                        name: "FK_CardRefunds_CardPayments_CardPaymentId",
                        column: x => x.CardPaymentId,
                        principalTable: "CardPayments",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CardRefunds_RegisterTransactions_OriginalTransactionId",
                        column: x => x.OriginalTransactionId,
                        principalTable: "RegisterTransactions",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_RegisterTransactions_CardPaymentId",
                table: "RegisterTransactions",
                column: "CardPaymentId",
                unique: true,
                filter: "[CardPaymentId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RegisterTransactions_CardRefundId",
                table: "RegisterTransactions",
                column: "CardRefundId",
                unique: true,
                filter: "[CardRefundId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegisterTransactions_Amount",
                table: "RegisterTransactions",
                sql: "[Amount] <> 0 OR ([Kind] IN (1, 2) AND ([Total] = 0 OR [CardAmount] IS NOT NULL))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegisterTransactions_CardAmountKind",
                table: "RegisterTransactions",
                sql: "[CardAmount] IS NULL OR [Kind] IN (1, 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegisterTransactions_PaymentMethodCard",
                table: "RegisterTransactions",
                sql: "[PaymentMethod] IS NULL OR ([PaymentMethod] = 1 AND [CardAmount] IS NULL) OR ([PaymentMethod] IN (2, 3) AND [CardAmount] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegisterTransactions_SaleColumns",
                table: "RegisterTransactions",
                sql: "([Kind] IN (1, 2) AND [Subtotal] IS NOT NULL AND [Total] IS NOT NULL AND [Total] = [Amount] + ISNULL([CardAmount], 0) AND [TurnoverAfter] IS NOT NULL AND [Reason] IS NULL) OR ([Kind] IN (3, 4) AND [Reason] IS NOT NULL AND [Subtotal] IS NULL AND [DiscountKind] IS NULL AND [DiscountValue] IS NULL AND [DiscountAmount] IS NULL AND [Total] IS NULL AND [PaymentMethod] IS NULL AND [Given] IS NULL AND [Change] IS NULL AND [TurnoverAfter] IS NULL AND [CancelsTransactionId] IS NULL AND [StockMovementId] IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_Registers_CardTerminalId",
                table: "Registers",
                column: "CardTerminalId");

            migrationBuilder.CreateIndex(
                name: "IX_CardPayments_DayId",
                table: "CardPayments",
                column: "DayId");

            migrationBuilder.CreateIndex(
                name: "IX_CardPayments_Status_Deadline",
                table: "CardPayments",
                columns: new[] { "Status", "Deadline" });

            migrationBuilder.CreateIndex(
                name: "UX_CardPayments_ActivePerRegister",
                table: "CardPayments",
                column: "RegisterId",
                unique: true,
                filter: "[Status] IN (1, 2, 3, 4)");

            migrationBuilder.CreateIndex(
                name: "UX_CardPayments_ActivePerTerminal",
                table: "CardPayments",
                column: "TerminalId",
                unique: true,
                filter: "[Status] IN (1, 2, 3, 4)");

            migrationBuilder.CreateIndex(
                name: "UX_CardPayments_SaleId",
                table: "CardPayments",
                column: "SaleId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CardRefunds_CardPaymentId",
                table: "CardRefunds",
                column: "CardPaymentId");

            migrationBuilder.CreateIndex(
                name: "UX_CardRefunds_OriginalTransactionId",
                table: "CardRefunds",
                column: "OriginalTransactionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_CardTerminals_NameKey",
                table: "CardTerminals",
                column: "NameKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_CardTerminals_ReaderId",
                table: "CardTerminals",
                column: "ReaderId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Registers_CardTerminals_CardTerminalId",
                table: "Registers",
                column: "CardTerminalId",
                principalTable: "CardTerminals",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_RegisterTransactions_CardPayments_CardPaymentId",
                table: "RegisterTransactions",
                column: "CardPaymentId",
                principalTable: "CardPayments",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_RegisterTransactions_CardRefunds_CardRefundId",
                table: "RegisterTransactions",
                column: "CardRefundId",
                principalTable: "CardRefunds",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Registers_CardTerminals_CardTerminalId",
                table: "Registers");

            migrationBuilder.DropForeignKey(
                name: "FK_RegisterTransactions_CardPayments_CardPaymentId",
                table: "RegisterTransactions");

            migrationBuilder.DropForeignKey(
                name: "FK_RegisterTransactions_CardRefunds_CardRefundId",
                table: "RegisterTransactions");

            migrationBuilder.DropTable(
                name: "CardRefunds");

            migrationBuilder.DropTable(
                name: "CardPayments");

            migrationBuilder.DropTable(
                name: "CardTerminals");

            migrationBuilder.DropIndex(
                name: "IX_RegisterTransactions_CardPaymentId",
                table: "RegisterTransactions");

            migrationBuilder.DropIndex(
                name: "IX_RegisterTransactions_CardRefundId",
                table: "RegisterTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RegisterTransactions_Amount",
                table: "RegisterTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RegisterTransactions_CardAmountKind",
                table: "RegisterTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RegisterTransactions_PaymentMethodCard",
                table: "RegisterTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RegisterTransactions_SaleColumns",
                table: "RegisterTransactions");

            migrationBuilder.DropIndex(
                name: "IX_Registers_CardTerminalId",
                table: "Registers");

            migrationBuilder.DropColumn(
                name: "CardAmount",
                table: "RegisterTransactions");

            migrationBuilder.DropColumn(
                name: "CardPaymentId",
                table: "RegisterTransactions");

            migrationBuilder.DropColumn(
                name: "CardRefundId",
                table: "RegisterTransactions");

            migrationBuilder.DropColumn(
                name: "CardTerminalId",
                table: "Registers");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegisterTransactions_Amount",
                table: "RegisterTransactions",
                sql: "[Amount] <> 0 OR ([Kind] IN (1, 2) AND [Total] = 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegisterTransactions_SaleColumns",
                table: "RegisterTransactions",
                sql: "([Kind] IN (1, 2) AND [Subtotal] IS NOT NULL AND [Total] IS NOT NULL AND [Total] = [Amount] AND [TurnoverAfter] IS NOT NULL AND [Reason] IS NULL) OR ([Kind] IN (3, 4) AND [Reason] IS NOT NULL AND [Subtotal] IS NULL AND [DiscountKind] IS NULL AND [DiscountValue] IS NULL AND [DiscountAmount] IS NULL AND [Total] IS NULL AND [PaymentMethod] IS NULL AND [Given] IS NULL AND [Change] IS NULL AND [TurnoverAfter] IS NULL AND [CancelsTransactionId] IS NULL AND [StockMovementId] IS NULL)");
        }
    }
}
