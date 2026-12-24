using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kilian.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Fiscalization : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // LabelPrintJobs becomes PrintJobs (features 006, 011, 012): the rows stay (Kind = 0), the label checks become per-kind checks.
            migrationBuilder.DropCheckConstraint(name: "CK_LabelPrintJobs_ArticleCount", table: "LabelPrintJobs");

            migrationBuilder.DropCheckConstraint(name: "CK_LabelPrintJobs_LabelCount", table: "LabelPrintJobs");

            migrationBuilder.DropCheckConstraint(name: "CK_LabelPrintJobs_Status", table: "LabelPrintJobs");

            migrationBuilder.RenameTable(name: "LabelPrintJobs", newName: "PrintJobs");

            migrationBuilder.Sql("EXEC sp_rename N'[dbo].[PK_LabelPrintJobs]', N'PK_PrintJobs', N'OBJECT'");

            migrationBuilder.RenameIndex(name: "IX_LabelPrintJobs_CreatedAt", table: "PrintJobs", newName: "IX_PrintJobs_CreatedAt");

            migrationBuilder.AlterColumn<string>(
                name: "Items",
                table: "PrintJobs",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AlterColumn<byte[]>(
                name: "ItemsHash",
                table: "PrintJobs",
                type: "binary(32)",
                nullable: true,
                oldClrType: typeof(byte[]),
                oldType: "binary(32)");

            migrationBuilder.AddColumn<byte>(
                name: "Kind",
                table: "PrintJobs",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddColumn<byte[]>(
                name: "Document",
                table: "PrintJobs",
                type: "varbinary(max)",
                nullable: true);

            migrationBuilder.AddCheckConstraint(name: "CK_PrintJobs_Kind", table: "PrintJobs", sql: "[Kind] BETWEEN 0 AND 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PrintJobs_ArticleCount",
                table: "PrintJobs",
                sql: "([Kind] = 0 AND [ArticleCount] BETWEEN 1 AND 500) OR ([Kind] = 1 AND [ArticleCount] = 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PrintJobs_LabelCount",
                table: "PrintJobs",
                sql: "([Kind] = 0 AND [LabelCount] BETWEEN 1 AND 25000) OR ([Kind] = 1 AND [LabelCount] = 0)");

            migrationBuilder.AddCheckConstraint(name: "CK_PrintJobs_Status", table: "PrintJobs", sql: "[Status] BETWEEN 0 AND 4");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PrintJobs_KindColumns",
                table: "PrintJobs",
                sql: "([Kind] = 0 AND [Items] IS NOT NULL AND [ItemsHash] IS NOT NULL AND [Document] IS NULL) " +
                     "OR ([Kind] = 1 AND [Items] IS NULL AND [ItemsHash] IS NULL AND [Document] IS NOT NULL)");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RegisterTransactions_Amount",
                table: "RegisterTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RegisterTransactions_Kind",
                table: "RegisterTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RegisterTransactions_SaleColumns",
                table: "RegisterTransactions");

            migrationBuilder.AddColumn<byte>(
                name: "RksvCategory",
                table: "TaxRates",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "DayId",
                table: "RegisterTransactions",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AddColumn<string>(
                name: "CashBoxIdentification",
                table: "Registers",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FiscalQueueId",
                table: "Registers",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FonDeregisteredAt",
                table: "Registers",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FonDeregisteredById",
                table: "Registers",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FonDeregisteredByName",
                table: "Registers",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FonRegisteredAt",
                table: "Registers",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FonRegisteredById",
                table: "Registers",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FonRegisteredByName",
                table: "Registers",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReceiptPrinterId",
                table: "Registers",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Denominations",
                table: "RegisterDayClosings",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CardLast4",
                table: "CardPayments",
                type: "char(4)",
                fixedLength: true,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CardType",
                table: "CardPayments",
                type: "varchar(20)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CompanyProfileVersions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Street = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    PostalCode = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Town = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Country = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    VatId = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Phone = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Website = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    HeaderText = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    FooterText = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    LogoPbm = table.Column<byte[]>(type: "varbinary(max)", nullable: true),
                    LogoWidth = table.Column<short>(type: "smallint", nullable: true),
                    LogoHeight = table.Column<short>(type: "smallint", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyProfileVersions", x => x.Id);
                    table.CheckConstraint("CK_CompanyProfileVersions_Logo", "([LogoPbm] IS NULL AND [LogoWidth] IS NULL AND [LogoHeight] IS NULL) OR ([LogoPbm] IS NOT NULL AND DATALENGTH([LogoPbm]) <= 16000 AND [LogoWidth] IS NOT NULL AND [LogoHeight] IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "FiscalConnectionStates",
                columns: table => new
                {
                    Id = table.Column<byte>(type: "tinyint", nullable: false),
                    LastEchoAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Outcome = table.Column<byte>(type: "tinyint", nullable: true),
                    HttpStatus = table.Column<short>(type: "smallint", nullable: true),
                    DurationMs = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FiscalConnectionStates", x => x.Id);
                    table.CheckConstraint("CK_FiscalConnectionStates_Id", "[Id] = 1");
                    table.CheckConstraint("CK_FiscalConnectionStates_Outcome", "[Outcome] IS NULL OR [Outcome] BETWEEN 0 AND 2");
                });

            migrationBuilder.CreateTable(
                name: "FiscalExports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RegisterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    From = table.Column<DateOnly>(type: "date", nullable: false),
                    To = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    RequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RequestedById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RequestedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: true),
                    ContentLength = table.Column<long>(type: "bigint", nullable: true),
                    FailureReason = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FiscalExports", x => x.Id);
                    table.CheckConstraint("CK_FiscalExports_Range", "[From] <= [To] AND DATEDIFF(DAY, [From], [To]) < 400");
                    table.CheckConstraint("CK_FiscalExports_Requested", "([RequestedAt] IS NULL AND [RequestedById] IS NULL AND [RequestedByName] IS NULL) OR ([RequestedAt] IS NOT NULL AND [RequestedById] IS NOT NULL AND [RequestedByName] IS NOT NULL)");
                    table.CheckConstraint("CK_FiscalExports_Status", "[Status] BETWEEN 0 AND 3");
                    table.ForeignKey(
                        name: "FK_FiscalExports_Registers_RegisterId",
                        column: x => x.RegisterId,
                        principalTable: "Registers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "FiscalOutages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RegisterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<byte>(type: "tinyint", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EndedByTransactionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AffectedCount = table.Column<int>(type: "int", nullable: false),
                    Cause = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ReportedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ReportedById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReportedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FiscalOutages", x => x.Id);
                    table.CheckConstraint("CK_FiscalOutages_Kind", "[Kind] BETWEEN 1 AND 2");
                    table.CheckConstraint("CK_FiscalOutages_Reported", "([ReportedAt] IS NULL AND [ReportedById] IS NULL AND [ReportedByName] IS NULL) OR ([ReportedAt] IS NOT NULL AND [ReportedById] IS NOT NULL AND [ReportedByName] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_FiscalOutages_RegisterTransactions_EndedByTransactionId",
                        column: x => x.EndedByTransactionId,
                        principalTable: "RegisterTransactions",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_FiscalOutages_Registers_RegisterId",
                        column: x => x.RegisterId,
                        principalTable: "Registers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "FiscalSettings",
                columns: table => new
                {
                    Id = table.Column<byte>(type: "tinyint", nullable: false),
                    ScuRegisteredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ScuRegisteredById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ScuRegisteredByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FiscalSettings", x => x.Id);
                    table.CheckConstraint("CK_FiscalSettings_Id", "[Id] = 1");
                    table.CheckConstraint("CK_FiscalSettings_ScuRegistered", "([ScuRegisteredAt] IS NULL AND [ScuRegisteredById] IS NULL AND [ScuRegisteredByName] IS NULL) OR ([ScuRegisteredAt] IS NOT NULL AND [ScuRegisteredById] IS NOT NULL AND [ScuRegisteredByName] IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "ReceiptPrints",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TransactionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Variant = table.Column<byte>(type: "tinyint", nullable: false),
                    PrinterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PrinterName = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    JobId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Automatic = table.Column<bool>(type: "bit", nullable: false, defaultValueSql: "0"),
                    RequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RequestedById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RequestedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Outcome = table.Column<byte>(type: "tinyint", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReceiptPrints", x => x.Id);
                    table.CheckConstraint("CK_ReceiptPrints_Outcome", "[Outcome] BETWEEN 0 AND 4");
                    table.CheckConstraint("CK_ReceiptPrints_Requested", "([RequestedAt] IS NULL AND [RequestedById] IS NULL AND [RequestedByName] IS NULL) OR ([RequestedAt] IS NOT NULL AND [RequestedById] IS NOT NULL AND [RequestedByName] IS NOT NULL)");
                    table.CheckConstraint("CK_ReceiptPrints_Variant", "[Variant] BETWEEN 1 AND 4");
                    table.ForeignKey(
                        name: "FK_ReceiptPrints_RegisterTransactions_TransactionId",
                        column: x => x.TransactionId,
                        principalTable: "RegisterTransactions",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "CompanyProfile",
                columns: table => new
                {
                    Id = table.Column<byte>(type: "tinyint", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Street = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    PostalCode = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Town = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Country = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    VatId = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Phone = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Website = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    HeaderText = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    FooterText = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    LogoPbm = table.Column<byte[]>(type: "varbinary(max)", nullable: true),
                    LogoWidth = table.Column<short>(type: "smallint", nullable: true),
                    LogoHeight = table.Column<short>(type: "smallint", nullable: true),
                    CurrentVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyProfile", x => x.Id);
                    table.CheckConstraint("CK_CompanyProfile_Id", "[Id] = 1");
                    table.CheckConstraint("CK_CompanyProfile_Logo", "([LogoPbm] IS NULL AND [LogoWidth] IS NULL AND [LogoHeight] IS NULL) OR ([LogoPbm] IS NOT NULL AND DATALENGTH([LogoPbm]) <= 16000 AND [LogoWidth] IS NOT NULL AND [LogoHeight] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_CompanyProfile_CompanyProfileVersions_CurrentVersionId",
                        column: x => x.CurrentVersionId,
                        principalTable: "CompanyProfileVersions",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "FiscalReceipts",
                columns: table => new
                {
                    TransactionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RegisterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    QueueId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    ReceiptCase = table.Column<long>(type: "bigint", nullable: false),
                    RegisterName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CompanyProfileVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    OutageReceiptAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    OutageId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReceiptIdentification = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CashBoxIdentification = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    QrData = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    SignatureCaption = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    TextSignatures = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    State = table.Column<long>(type: "bigint", nullable: true),
                    SignedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ResponseMoment = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CheckedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CheckedById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CheckedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FiscalReceipts", x => x.TransactionId);
                    table.CheckConstraint("CK_FiscalReceipts_Checked", "([CheckedAt] IS NULL AND [CheckedById] IS NULL AND [CheckedByName] IS NULL) OR ([CheckedAt] IS NOT NULL AND [CheckedById] IS NOT NULL AND [CheckedByName] IS NOT NULL)");
                    table.CheckConstraint("CK_FiscalReceipts_Identification", "[Status] = 0 OR [ReceiptIdentification] IS NOT NULL");
                    table.CheckConstraint("CK_FiscalReceipts_Status", "[Status] BETWEEN 0 AND 3");
                    table.ForeignKey(
                        name: "FK_FiscalReceipts_CompanyProfileVersions_CompanyProfileVersionId",
                        column: x => x.CompanyProfileVersionId,
                        principalTable: "CompanyProfileVersions",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_FiscalReceipts_FiscalOutages_OutageId",
                        column: x => x.OutageId,
                        principalTable: "FiscalOutages",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_FiscalReceipts_RegisterTransactions_TransactionId",
                        column: x => x.TransactionId,
                        principalTable: "RegisterTransactions",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "RegisterFiscalStates",
                columns: table => new
                {
                    RegisterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    OpenOutageId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LastPeriodReceiptMonth = table.Column<DateOnly>(type: "date", nullable: true),
                    LastState = table.Column<long>(type: "bigint", nullable: true),
                    CertificateSerial = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    PendingCount = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegisterFiscalStates", x => x.RegisterId);
                    table.CheckConstraint("CK_RegisterFiscalStates_Status", "[Status] BETWEEN 0 AND 3");
                    table.ForeignKey(
                        name: "FK_RegisterFiscalStates_FiscalOutages_OpenOutageId",
                        column: x => x.OpenOutageId,
                        principalTable: "FiscalOutages",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_RegisterFiscalStates_Registers_RegisterId",
                        column: x => x.RegisterId,
                        principalTable: "Registers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FiscalRequests",
                columns: table => new
                {
                    OperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TransactionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Mode = table.Column<byte>(type: "tinyint", nullable: false),
                    Body = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    BodyHash = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    HandedOutAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    HttpStatus = table.Column<short>(type: "smallint", nullable: true),
                    ResponseBody = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FiscalRequests", x => x.OperationId);
                    table.CheckConstraint("CK_FiscalRequests_Mode", "[Mode] BETWEEN 1 AND 3");
                    table.ForeignKey(
                        name: "FK_FiscalRequests_FiscalReceipts_TransactionId",
                        column: x => x.TransactionId,
                        principalTable: "FiscalReceipts",
                        principalColumn: "TransactionId");
                });

            migrationBuilder.InsertData(
                table: "FiscalConnectionStates",
                columns: new[] { "Id", "DurationMs", "HttpStatus", "LastEchoAt", "Outcome" },
                values: new object[] { (byte)1, null, null, null, null });

            migrationBuilder.InsertData(
                table: "FiscalSettings",
                columns: new[] { "Id", "ScuRegisteredAt", "ScuRegisteredById", "ScuRegisteredByName" },
                values: new object[] { (byte)1, null, null, null });

            // Data steps: RKSV categories of the existing tax rates, and a fiscal state per existing register.
            migrationBuilder.Sql("UPDATE [TaxRates] SET [RksvCategory] = CASE [Percentage] WHEN 20 THEN 1 WHEN 10 THEN 2 WHEN 13 THEN 3 WHEN 0 THEN 4 END WHERE [Percentage] IN (20, 10, 13, 0)");

            migrationBuilder.Sql("INSERT INTO [RegisterFiscalStates] ([RegisterId], [Status], [PendingCount]) SELECT [Id], 0, 0 FROM [Registers]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TaxRates_RksvCategory",
                table: "TaxRates",
                sql: "[RksvCategory] IS NULL OR [RksvCategory] BETWEEN 1 AND 5");

            migrationBuilder.CreateIndex(
                name: "IX_RegisterTransactions_RegisterId_RecordedAt",
                table: "RegisterTransactions",
                columns: new[] { "RegisterId", "RecordedAt" })
                .Annotation("SqlServer:Include", new[] { "Kind", "Number" });

            migrationBuilder.CreateIndex(
                name: "UX_RegisterTransactions_StartReceipt",
                table: "RegisterTransactions",
                column: "RegisterId",
                unique: true,
                filter: "[Kind] = 5");

            migrationBuilder.CreateIndex(
                name: "UX_RegisterTransactions_StopReceipt",
                table: "RegisterTransactions",
                column: "RegisterId",
                unique: true,
                filter: "[Kind] = 9");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegisterTransactions_Amount",
                table: "RegisterTransactions",
                sql: "[Amount] <> 0 OR ([Kind] IN (1, 2) AND ([Total] = 0 OR [CardAmount] IS NOT NULL)) OR [Kind] BETWEEN 5 AND 9");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegisterTransactions_Day",
                table: "RegisterTransactions",
                sql: "([Kind] BETWEEN 1 AND 4 AND [DayId] IS NOT NULL) OR ([Kind] BETWEEN 5 AND 9 AND [DayId] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegisterTransactions_Kind",
                table: "RegisterTransactions",
                sql: "[Kind] BETWEEN 1 AND 9");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegisterTransactions_SaleColumns",
                table: "RegisterTransactions",
                sql: "([Kind] IN (1, 2) AND [Subtotal] IS NOT NULL AND [Total] IS NOT NULL AND [Total] = [Amount] + ISNULL([CardAmount], 0) AND [TurnoverAfter] IS NOT NULL AND [Reason] IS NULL) OR ([Kind] IN (3, 4) AND [Reason] IS NOT NULL AND [Subtotal] IS NULL AND [DiscountKind] IS NULL AND [DiscountValue] IS NULL AND [DiscountAmount] IS NULL AND [Total] IS NULL AND [PaymentMethod] IS NULL AND [Given] IS NULL AND [Change] IS NULL AND [TurnoverAfter] IS NULL AND [CancelsTransactionId] IS NULL AND [StockMovementId] IS NULL) OR ([Kind] BETWEEN 5 AND 9 AND [Reason] IS NULL AND [Subtotal] IS NULL AND [DiscountKind] IS NULL AND [DiscountValue] IS NULL AND [DiscountAmount] IS NULL AND [Total] IS NULL AND [PaymentMethod] IS NULL AND [Given] IS NULL AND [Change] IS NULL AND [TurnoverAfter] IS NULL AND [CancelsTransactionId] IS NULL AND [StockMovementId] IS NULL AND [CardAmount] IS NULL AND [CardPaymentId] IS NULL AND [CardRefundId] IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_Registers_ReceiptPrinterId",
                table: "Registers",
                column: "ReceiptPrinterId");

            migrationBuilder.CreateIndex(
                name: "UX_Registers_FiscalQueueId",
                table: "Registers",
                column: "FiscalQueueId",
                unique: true,
                filter: "[FiscalQueueId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Registers_FonDeregistered",
                table: "Registers",
                sql: "([FonDeregisteredAt] IS NULL AND [FonDeregisteredById] IS NULL AND [FonDeregisteredByName] IS NULL) OR ([FonDeregisteredAt] IS NOT NULL AND [FonDeregisteredById] IS NOT NULL AND [FonDeregisteredByName] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Registers_FonRegistered",
                table: "Registers",
                sql: "([FonRegisteredAt] IS NULL AND [FonRegisteredById] IS NULL AND [FonRegisteredByName] IS NULL) OR ([FonRegisteredAt] IS NOT NULL AND [FonRegisteredById] IS NOT NULL AND [FonRegisteredByName] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Printers_DefaultIsLabel",
                table: "Printers",
                sql: "[IsDefault] = 0 OR [Model] = 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CardPayments_CardLast4",
                table: "CardPayments",
                sql: "[CardLast4] IS NULL OR [CardLast4] NOT LIKE '%[^0-9]%'");

            migrationBuilder.CreateIndex(
                name: "IX_CompanyProfile_CurrentVersionId",
                table: "CompanyProfile",
                column: "CurrentVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_FiscalExports_RegisterId_To",
                table: "FiscalExports",
                columns: new[] { "RegisterId", "To" });

            migrationBuilder.CreateIndex(
                name: "IX_FiscalOutages_EndedByTransactionId",
                table: "FiscalOutages",
                column: "EndedByTransactionId");

            migrationBuilder.CreateIndex(
                name: "UX_FiscalOutages_OpenPerRegister",
                table: "FiscalOutages",
                column: "RegisterId",
                unique: true,
                filter: "[EndedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_FiscalReceipts_CompanyProfileVersionId",
                table: "FiscalReceipts",
                column: "CompanyProfileVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_FiscalReceipts_OutageId",
                table: "FiscalReceipts",
                column: "OutageId");

            migrationBuilder.CreateIndex(
                name: "IX_FiscalReceipts_Pending",
                table: "FiscalReceipts",
                columns: new[] { "QueueId", "Status", "Number" },
                filter: "[Status] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_FiscalReceipts_RegisterId_Number",
                table: "FiscalReceipts",
                columns: new[] { "RegisterId", "Number" });

            migrationBuilder.CreateIndex(
                name: "IX_FiscalRequests_TransactionId",
                table: "FiscalRequests",
                column: "TransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptPrints_Queued",
                table: "ReceiptPrints",
                column: "RequestedAt",
                filter: "[Outcome] = 4");

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptPrints_TransactionId",
                table: "ReceiptPrints",
                column: "TransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_RegisterFiscalStates_OpenOutageId",
                table: "RegisterFiscalStates",
                column: "OpenOutageId");

            migrationBuilder.AddForeignKey(
                name: "FK_Registers_Printers_ReceiptPrinterId",
                table: "Registers",
                column: "ReceiptPrinterId",
                principalTable: "Printers",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Registers_Printers_ReceiptPrinterId",
                table: "Registers");

            migrationBuilder.DropTable(
                name: "CompanyProfile");

            migrationBuilder.DropTable(
                name: "FiscalConnectionStates");

            migrationBuilder.DropTable(
                name: "FiscalExports");

            migrationBuilder.DropTable(
                name: "FiscalRequests");

            migrationBuilder.DropTable(
                name: "FiscalSettings");

            // Raw SQL: the model at this point is the previous one, which has no PrintJobs table or Kind column.
            migrationBuilder.Sql("DELETE FROM [PrintJobs] WHERE [Kind] <> 0");

            migrationBuilder.Sql("ALTER TABLE [PrintJobs] DROP CONSTRAINT [CK_PrintJobs_KindColumns], [CK_PrintJobs_Kind], [CK_PrintJobs_ArticleCount], [CK_PrintJobs_LabelCount], [CK_PrintJobs_Status]");

            migrationBuilder.Sql("DECLARE @c sysname = (SELECT [name] FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'[PrintJobs]') AND parent_column_id = (SELECT column_id FROM sys.columns WHERE object_id = OBJECT_ID(N'[PrintJobs]') AND name = 'Kind')); EXEC(N'ALTER TABLE [PrintJobs] DROP CONSTRAINT [' + @c + N']')");

            migrationBuilder.Sql("ALTER TABLE [PrintJobs] DROP COLUMN [Kind], [Document]");

            migrationBuilder.Sql("ALTER TABLE [PrintJobs] ALTER COLUMN [Items] nvarchar(max) NOT NULL");

            migrationBuilder.Sql("ALTER TABLE [PrintJobs] ALTER COLUMN [ItemsHash] binary(32) NOT NULL");

            migrationBuilder.Sql("EXEC sp_rename N'[dbo].[PrintJobs].[IX_PrintJobs_CreatedAt]', N'IX_LabelPrintJobs_CreatedAt', N'INDEX'");

            migrationBuilder.Sql("EXEC sp_rename N'[dbo].[PK_PrintJobs]', N'PK_LabelPrintJobs', N'OBJECT'");

            migrationBuilder.Sql("EXEC sp_rename N'[dbo].[PrintJobs]', N'LabelPrintJobs'");

            migrationBuilder.Sql("ALTER TABLE [LabelPrintJobs] ADD CONSTRAINT [CK_LabelPrintJobs_ArticleCount] CHECK ([ArticleCount] BETWEEN 1 AND 500), CONSTRAINT [CK_LabelPrintJobs_LabelCount] CHECK ([LabelCount] BETWEEN 1 AND 25000), CONSTRAINT [CK_LabelPrintJobs_Status] CHECK ([Status] BETWEEN 0 AND 4)");

            migrationBuilder.DropTable(
                name: "ReceiptPrints");

            migrationBuilder.DropTable(
                name: "RegisterFiscalStates");

            migrationBuilder.DropTable(
                name: "FiscalReceipts");

            migrationBuilder.DropTable(
                name: "CompanyProfileVersions");

            migrationBuilder.DropTable(
                name: "FiscalOutages");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TaxRates_RksvCategory",
                table: "TaxRates");

            migrationBuilder.DropIndex(
                name: "IX_RegisterTransactions_RegisterId_RecordedAt",
                table: "RegisterTransactions");

            migrationBuilder.DropIndex(
                name: "UX_RegisterTransactions_StartReceipt",
                table: "RegisterTransactions");

            migrationBuilder.DropIndex(
                name: "UX_RegisterTransactions_StopReceipt",
                table: "RegisterTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RegisterTransactions_Amount",
                table: "RegisterTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RegisterTransactions_Day",
                table: "RegisterTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RegisterTransactions_Kind",
                table: "RegisterTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RegisterTransactions_SaleColumns",
                table: "RegisterTransactions");

            migrationBuilder.DropIndex(
                name: "IX_Registers_ReceiptPrinterId",
                table: "Registers");

            migrationBuilder.DropIndex(
                name: "UX_Registers_FiscalQueueId",
                table: "Registers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Registers_FonDeregistered",
                table: "Registers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Registers_FonRegistered",
                table: "Registers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Printers_DefaultIsLabel",
                table: "Printers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CardPayments_CardLast4",
                table: "CardPayments");

            migrationBuilder.DropColumn(
                name: "RksvCategory",
                table: "TaxRates");

            migrationBuilder.DropColumn(
                name: "CashBoxIdentification",
                table: "Registers");

            migrationBuilder.DropColumn(
                name: "FiscalQueueId",
                table: "Registers");

            migrationBuilder.DropColumn(
                name: "FonDeregisteredAt",
                table: "Registers");

            migrationBuilder.DropColumn(
                name: "FonDeregisteredById",
                table: "Registers");

            migrationBuilder.DropColumn(
                name: "FonDeregisteredByName",
                table: "Registers");

            migrationBuilder.DropColumn(
                name: "FonRegisteredAt",
                table: "Registers");

            migrationBuilder.DropColumn(
                name: "FonRegisteredById",
                table: "Registers");

            migrationBuilder.DropColumn(
                name: "FonRegisteredByName",
                table: "Registers");

            migrationBuilder.DropColumn(
                name: "ReceiptPrinterId",
                table: "Registers");

            migrationBuilder.DropColumn(
                name: "Denominations",
                table: "RegisterDayClosings");

            migrationBuilder.DropColumn(
                name: "CardLast4",
                table: "CardPayments");

            migrationBuilder.DropColumn(
                name: "CardType",
                table: "CardPayments");

            migrationBuilder.AlterColumn<Guid>(
                name: "DayId",
                table: "RegisterTransactions",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegisterTransactions_Amount",
                table: "RegisterTransactions",
                sql: "[Amount] <> 0 OR ([Kind] IN (1, 2) AND ([Total] = 0 OR [CardAmount] IS NOT NULL))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegisterTransactions_Kind",
                table: "RegisterTransactions",
                sql: "[Kind] BETWEEN 1 AND 4");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegisterTransactions_SaleColumns",
                table: "RegisterTransactions",
                sql: "([Kind] IN (1, 2) AND [Subtotal] IS NOT NULL AND [Total] IS NOT NULL AND [Total] = [Amount] + ISNULL([CardAmount], 0) AND [TurnoverAfter] IS NOT NULL AND [Reason] IS NULL) OR ([Kind] IN (3, 4) AND [Reason] IS NOT NULL AND [Subtotal] IS NULL AND [DiscountKind] IS NULL AND [DiscountValue] IS NULL AND [DiscountAmount] IS NULL AND [Total] IS NULL AND [PaymentMethod] IS NULL AND [Given] IS NULL AND [Change] IS NULL AND [TurnoverAfter] IS NULL AND [CancelsTransactionId] IS NULL AND [StockMovementId] IS NULL)");

        }
    }
}
