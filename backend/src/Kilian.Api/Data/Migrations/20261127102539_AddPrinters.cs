using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kilian.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPrinters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PrinterId",
                table: "LabelPrintJobs",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PrinterCommands",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PrinterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Command = table.Column<byte>(type: "tinyint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    RemovedJobs = table.Column<int>(type: "int", nullable: true),
                    RemovedLabels = table.Column<int>(type: "int", nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrinterCommands", x => x.Id);
                    table.CheckConstraint("CK_PrinterCommands_Command", "[Command] = 0");
                    table.CheckConstraint("CK_PrinterCommands_Status", "[Status] BETWEEN 0 AND 3");
                });

            migrationBuilder.CreateTable(
                name: "Printers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false, collation: "Latin1_General_100_CI_AS"),
                    Model = table.Column<byte>(type: "tinyint", nullable: false),
                    IsDefault = table.Column<bool>(type: "bit", nullable: false),
                    CertificateDer = table.Column<byte[]>(type: "varbinary(4096)", nullable: true),
                    CertificateThumbprint = table.Column<string>(type: "char(40)", nullable: true),
                    CertificateNotAfter = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CertificateUploadedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    NameKey = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false, computedColumnSql: "UPPER([Name])", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Printers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PrinterStates",
                columns: table => new
                {
                    PrinterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: true),
                    Message = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ReportedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Queue = table.Column<string>(type: "nvarchar(max)", nullable: false, defaultValue: "[]"),
                    QueueMore = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    RefusedAttemptAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrinterStates", x => x.PrinterId);
                    table.CheckConstraint("CK_PrinterStates_Status", "[Status] IS NULL OR [Status] BETWEEN 0 AND 4");
                    table.ForeignKey(
                        name: "FK_PrinterStates_Printers_PrinterId",
                        column: x => x.PrinterId,
                        principalTable: "Printers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PrinterCommands_CreatedAt",
                table: "PrinterCommands",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "UX_Printers_CertificateThumbprint",
                table: "Printers",
                column: "CertificateThumbprint",
                unique: true,
                filter: "[CertificateThumbprint] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Printers_Default",
                table: "Printers",
                column: "IsDefault",
                unique: true,
                filter: "[IsDefault] = 1");

            migrationBuilder.CreateIndex(
                name: "UX_Printers_NameKey",
                table: "Printers",
                column: "NameKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PrinterCommands");

            migrationBuilder.DropTable(
                name: "PrinterStates");

            migrationBuilder.DropTable(
                name: "Printers");

            migrationBuilder.DropColumn(
                name: "PrinterId",
                table: "LabelPrintJobs");
        }
    }
}
