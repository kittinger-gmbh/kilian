using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kilian.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddInventory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EffectiveAt",
                table: "StockMovements",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "InventoryRunId",
                table: "StockMovements",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EffectiveAt",
                table: "StockEntries",
                type: "datetimeoffset",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<decimal>(
                name: "Valuation",
                table: "Articles",
                type: "decimal(7,2)",
                precision: 7,
                scale: 2,
                nullable: true);

            // Back-fill the effective time of finalized movements and their ledger rows from FinalizedAt (research R3), before the
            // indexes over it are created; drafts keep NULL. Ledger rows of finalized movements only exist for finalized movements.
            migrationBuilder.Sql("UPDATE StockMovements SET EffectiveAt = FinalizedAt WHERE Status = 2 AND FinalizedAt IS NOT NULL");
            migrationBuilder.Sql("UPDATE e SET e.EffectiveAt = m.FinalizedAt FROM StockEntries e JOIN StockMovements m ON m.Id = e.MovementId WHERE m.FinalizedAt IS NOT NULL");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_Status_FinalizedAt_Id",
                table: "StockMovements");

            migrationBuilder.DropIndex(
                name: "IX_StockEntries_LocationId_ArticleId",
                table: "StockEntries");

            migrationBuilder.CreateTable(
                name: "InventoryRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InventoryDate = table.Column<DateOnly>(type: "date", nullable: false),
                    CutoffAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedById = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CreatedByName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    LastChangedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastChangedById = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    LastChangedByName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    BookedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    BookedByName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryRuns", x => x.Id);
                    table.CheckConstraint("CK_InventoryRuns_BookedHasMovement", "([Status] = 3 AND [MovementId] IS NOT NULL AND [BookedAt] IS NOT NULL) OR ([Status] <> 3 AND [MovementId] IS NULL AND [BookedAt] IS NULL)");
                    table.ForeignKey(
                        name: "FK_InventoryRuns_StockLocations_LocationId",
                        column: x => x.LocationId,
                        principalTable: "StockLocations",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_InventoryRuns_StockMovements_MovementId",
                        column: x => x.MovementId,
                        principalTable: "StockMovements",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "InventoryBookingLines",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ArticleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ArticleName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ManufacturerNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    VendorName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CalculationFactor = table.Column<decimal>(type: "decimal(3,2)", precision: 3, scale: 2, nullable: false),
                    UnitValue = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: false),
                    ValueBasis = table.Column<byte>(type: "tinyint", nullable: false),
                    StockBefore = table.Column<decimal>(type: "decimal(9,3)", precision: 9, scale: 3, nullable: false),
                    Counted = table.Column<decimal>(type: "decimal(9,3)", precision: 9, scale: 3, nullable: false),
                    CountedValue = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: false),
                    Change = table.Column<decimal>(type: "decimal(9,3)", precision: 9, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryBookingLines", x => new { x.RunId, x.ArticleId });
                    table.ForeignKey(
                        name: "FK_InventoryBookingLines_InventoryRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "InventoryRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "InventoryEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RunId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ArticleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(8,3)", precision: 8, scale: 3, nullable: false),
                    Valuation = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: false),
                    IsValuationAdjusted = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedById = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CreatedByName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    LastChangedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastChangedById = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    LastChangedByName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryEntries", x => x.Id);
                    table.CheckConstraint("CK_InventoryEntries_Quantity", "[Quantity] > 0");
                    table.CheckConstraint("CK_InventoryEntries_Valuation", "[Valuation] >= 0");
                    table.ForeignKey(
                        name: "FK_InventoryEntries_Articles_ArticleId",
                        column: x => x.ArticleId,
                        principalTable: "Articles",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_InventoryEntries_InventoryRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "InventoryRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "MovementReasons",
                columns: new[] { "Id", "FixedKind", "IsActive", "Name" },
                values: new object[] { new Guid("00000000-0000-7000-8000-000000000005"), (byte)5, true, "Inventur" });

            // The Created history entry of the seeded reason, written by "System" (as 005 did for the four others).
            migrationBuilder.InsertData(
                table: "HistoryEntries",
                columns: new[] { "EntityType", "EntityId", "Event", "OccurredAt", "ActorId", "ActorName", "Changes" },
                values: new object[] { 6, new Guid("00000000-0000-7000-8000-000000000005"), 0, new DateTimeOffset(2026, 11, 7, 0, 0, 0, TimeSpan.Zero), "system", "System", "[{\"field\":\"name\",\"old\":null,\"new\":\"Inventur\"},{\"field\":\"isActive\",\"old\":null,\"new\":true}]" });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_InventoryRunId",
                table: "StockMovements",
                column: "InventoryRunId",
                unique: true,
                filter: "[InventoryRunId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_Status_EffectiveAt_Id",
                table: "StockMovements",
                columns: new[] { "Status", "EffectiveAt", "Id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_StockEntries_LocationId_ArticleId_EffectiveAt",
                table: "StockEntries",
                columns: new[] { "LocationId", "ArticleId", "EffectiveAt" })
                .Annotation("SqlServer:Include", new[] { "Delta" });

            migrationBuilder.CreateIndex(
                name: "IX_InventoryEntries_ArticleId_IsValuationAdjusted",
                table: "InventoryEntries",
                columns: new[] { "ArticleId", "IsValuationAdjusted" })
                .Annotation("SqlServer:Include", new[] { "RunId" });

            migrationBuilder.CreateIndex(
                name: "IX_InventoryEntries_RunId_ArticleId",
                table: "InventoryEntries",
                columns: new[] { "RunId", "ArticleId" })
                .Annotation("SqlServer:Include", new[] { "Quantity", "Valuation" });

            migrationBuilder.CreateIndex(
                name: "IX_InventoryEntries_RunId_CreatedAt_Id",
                table: "InventoryEntries",
                columns: new[] { "RunId", "CreatedAt", "Id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_InventoryRuns_LocationId_Status_InventoryDate",
                table: "InventoryRuns",
                columns: new[] { "LocationId", "Status", "InventoryDate" },
                descending: new[] { false, false, true });

            migrationBuilder.CreateIndex(
                name: "IX_InventoryRuns_MovementId",
                table: "InventoryRuns",
                column: "MovementId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryRuns_Status_InventoryDate",
                table: "InventoryRuns",
                columns: new[] { "Status", "InventoryDate" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "UX_InventoryRuns_OneUnbookedPerLocation",
                table: "InventoryRuns",
                column: "LocationId",
                unique: true,
                filter: "[Status] <> 3");

            migrationBuilder.AddForeignKey(
                name: "FK_StockMovements_InventoryRuns_InventoryRunId",
                table: "StockMovements",
                column: "InventoryRunId",
                principalTable: "InventoryRuns",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_StockMovements_InventoryRuns_InventoryRunId",
                table: "StockMovements");

            migrationBuilder.DropTable(
                name: "InventoryBookingLines");

            migrationBuilder.DropTable(
                name: "InventoryEntries");

            migrationBuilder.DropTable(
                name: "InventoryRuns");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_InventoryRunId",
                table: "StockMovements");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_Status_EffectiveAt_Id",
                table: "StockMovements");

            migrationBuilder.DropIndex(
                name: "IX_StockEntries_LocationId_ArticleId_EffectiveAt",
                table: "StockEntries");

            migrationBuilder.Sql("DELETE FROM HistoryEntries WHERE EntityType = 6 AND ActorId = 'system' AND EntityId = '00000000-0000-7000-8000-000000000005'");

            migrationBuilder.DeleteData(
                table: "MovementReasons",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-7000-8000-000000000005"));

            migrationBuilder.DropColumn(
                name: "EffectiveAt",
                table: "StockMovements");

            migrationBuilder.DropColumn(
                name: "InventoryRunId",
                table: "StockMovements");

            migrationBuilder.DropColumn(
                name: "EffectiveAt",
                table: "StockEntries");

            migrationBuilder.DropColumn(
                name: "Valuation",
                table: "Articles");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_Status_FinalizedAt_Id",
                table: "StockMovements",
                columns: new[] { "Status", "FinalizedAt", "Id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_StockEntries_LocationId_ArticleId",
                table: "StockEntries",
                columns: new[] { "LocationId", "ArticleId" })
                .Annotation("SqlServer:Include", new[] { "Delta" });
        }
    }
}
