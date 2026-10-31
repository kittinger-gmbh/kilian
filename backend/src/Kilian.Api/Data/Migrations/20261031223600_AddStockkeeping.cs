using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Kilian.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddStockkeeping : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MovementReasons",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_CI_AS"),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    FixedKind = table.Column<byte>(type: "tinyint", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MovementReasons", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StockLocations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_CI_AS"),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockLocations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StockMovements",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Type = table.Column<byte>(type: "tinyint", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    ReasonId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    VendorId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SourceLocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DestinationLocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RevertsMovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedById = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CreatedByName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    LastChangedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastChangedById = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    LastChangedByName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    FinalizedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    FinalizedByName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockMovements", x => x.Id);
                    table.CheckConstraint("CK_StockMovements_CorrectionNoVendorNoLocations", "[Type] <> 3 OR ([VendorId] IS NULL AND [SourceLocationId] IS NULL AND [DestinationLocationId] IS NULL)");
                    table.CheckConstraint("CK_StockMovements_DeliveryNoLocations", "[Type] <> 1 OR ([SourceLocationId] IS NULL AND [DestinationLocationId] IS NULL)");
                    table.CheckConstraint("CK_StockMovements_FinalizedHasDate", "[Status] <> 2 OR [FinalizedAt] IS NOT NULL");
                    table.CheckConstraint("CK_StockMovements_TransferNoVendor", "[Type] <> 2 OR [VendorId] IS NULL");
                    table.ForeignKey(
                        name: "FK_StockMovements_MovementReasons_ReasonId",
                        column: x => x.ReasonId,
                        principalTable: "MovementReasons",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StockMovements_StockLocations_DestinationLocationId",
                        column: x => x.DestinationLocationId,
                        principalTable: "StockLocations",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StockMovements_StockLocations_SourceLocationId",
                        column: x => x.SourceLocationId,
                        principalTable: "StockLocations",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StockMovements_StockMovements_RevertsMovementId",
                        column: x => x.RevertsMovementId,
                        principalTable: "StockMovements",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StockMovements_Vendors_VendorId",
                        column: x => x.VendorId,
                        principalTable: "Vendors",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "StockEntries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ArticleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Delta = table.Column<decimal>(type: "decimal(8,3)", precision: 8, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockEntries", x => x.Id);
                    table.CheckConstraint("CK_StockEntries_Delta", "[Delta] <> 0");
                    table.ForeignKey(
                        name: "FK_StockEntries_Articles_ArticleId",
                        column: x => x.ArticleId,
                        principalTable: "Articles",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StockEntries_StockLocations_LocationId",
                        column: x => x.LocationId,
                        principalTable: "StockLocations",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StockEntries_StockMovements_MovementId",
                        column: x => x.MovementId,
                        principalTable: "StockMovements",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "StockMovementLines",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Position = table.Column<short>(type: "smallint", nullable: false),
                    ArticleId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ArticleName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Quantity = table.Column<decimal>(type: "decimal(8,3)", precision: 8, scale: 3, nullable: true),
                    EnteredAs = table.Column<byte>(type: "tinyint", nullable: true),
                    BaseStock = table.Column<decimal>(type: "decimal(9,3)", precision: 9, scale: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockMovementLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StockMovementLines_Articles_ArticleId",
                        column: x => x.ArticleId,
                        principalTable: "Articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_StockMovementLines_StockLocations_LocationId",
                        column: x => x.LocationId,
                        principalTable: "StockLocations",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StockMovementLines_StockMovements_MovementId",
                        column: x => x.MovementId,
                        principalTable: "StockMovements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "StockMovementLocations",
                columns: table => new
                {
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Position = table.Column<byte>(type: "tinyint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockMovementLocations", x => new { x.MovementId, x.LocationId });
                    table.ForeignKey(
                        name: "FK_StockMovementLocations_StockLocations_LocationId",
                        column: x => x.LocationId,
                        principalTable: "StockLocations",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StockMovementLocations_StockMovements_MovementId",
                        column: x => x.MovementId,
                        principalTable: "StockMovements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "StockMovementLineCounts",
                columns: table => new
                {
                    LineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(8,3)", precision: 8, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockMovementLineCounts", x => new { x.LineId, x.LocationId });
                    table.ForeignKey(
                        name: "FK_StockMovementLineCounts_StockLocations_LocationId",
                        column: x => x.LocationId,
                        principalTable: "StockLocations",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StockMovementLineCounts_StockMovementLines_LineId",
                        column: x => x.LineId,
                        principalTable: "StockMovementLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "MovementReasons",
                columns: new[] { "Id", "FixedKind", "IsActive", "Name" },
                values: new object[,]
                {
                    { new Guid("00000000-0000-7000-8000-000000000001"), (byte)1, true, "Einkauf" },
                    { new Guid("00000000-0000-7000-8000-000000000002"), (byte)2, true, "Verkauf" },
                    { new Guid("00000000-0000-7000-8000-000000000003"), (byte)3, true, "Umlagerung" },
                    { new Guid("00000000-0000-7000-8000-000000000004"), (byte)4, true, "Storno" }
                });

            // One Created history entry per seeded reason, written by "System" (HistoryEntries.Id is an identity column).
            var seededAt = new DateTimeOffset(2026, 10, 31, 0, 0, 0, TimeSpan.Zero);
            migrationBuilder.InsertData(
                table: "HistoryEntries",
                columns: new[] { "EntityType", "EntityId", "Event", "OccurredAt", "ActorId", "ActorName", "Changes" },
                values: new object[,]
                {
                    { 6, new Guid("00000000-0000-7000-8000-000000000001"), 0, seededAt, "system", "System", "[{\"field\":\"name\",\"old\":null,\"new\":\"Einkauf\"},{\"field\":\"isActive\",\"old\":null,\"new\":true}]" },
                    { 6, new Guid("00000000-0000-7000-8000-000000000002"), 0, seededAt, "system", "System", "[{\"field\":\"name\",\"old\":null,\"new\":\"Verkauf\"},{\"field\":\"isActive\",\"old\":null,\"new\":true}]" },
                    { 6, new Guid("00000000-0000-7000-8000-000000000003"), 0, seededAt, "system", "System", "[{\"field\":\"name\",\"old\":null,\"new\":\"Umlagerung\"},{\"field\":\"isActive\",\"old\":null,\"new\":true}]" },
                    { 6, new Guid("00000000-0000-7000-8000-000000000004"), 0, seededAt, "system", "System", "[{\"field\":\"name\",\"old\":null,\"new\":\"Storno\"},{\"field\":\"isActive\",\"old\":null,\"new\":true}]" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_MovementReasons_FixedKind",
                table: "MovementReasons",
                column: "FixedKind",
                unique: true,
                filter: "[FixedKind] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MovementReasons_Name",
                table: "MovementReasons",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockEntries_ArticleId_LocationId",
                table: "StockEntries",
                columns: new[] { "ArticleId", "LocationId" })
                .Annotation("SqlServer:Include", new[] { "Delta" });

            migrationBuilder.CreateIndex(
                name: "IX_StockEntries_LocationId_ArticleId",
                table: "StockEntries",
                columns: new[] { "LocationId", "ArticleId" })
                .Annotation("SqlServer:Include", new[] { "Delta" });

            migrationBuilder.CreateIndex(
                name: "IX_StockEntries_MovementId",
                table: "StockEntries",
                column: "MovementId");

            migrationBuilder.CreateIndex(
                name: "IX_StockLocations_Name",
                table: "StockLocations",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockMovementLineCounts_LocationId",
                table: "StockMovementLineCounts",
                column: "LocationId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovementLines_ArticleId",
                table: "StockMovementLines",
                column: "ArticleId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovementLines_LocationId",
                table: "StockMovementLines",
                column: "LocationId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovementLines_MovementId_ArticleId_LocationId",
                table: "StockMovementLines",
                columns: new[] { "MovementId", "ArticleId", "LocationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockMovementLocations_LocationId",
                table: "StockMovementLocations",
                column: "LocationId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_DestinationLocationId",
                table: "StockMovements",
                column: "DestinationLocationId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_Number",
                table: "StockMovements",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_ReasonId",
                table: "StockMovements",
                column: "ReasonId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_RevertsMovementId",
                table: "StockMovements",
                column: "RevertsMovementId",
                unique: true,
                filter: "[RevertsMovementId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_SourceLocationId",
                table: "StockMovements",
                column: "SourceLocationId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_Status_FinalizedAt_Number",
                table: "StockMovements",
                columns: new[] { "Status", "FinalizedAt", "Number" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_Status_LastChangedAt",
                table: "StockMovements",
                columns: new[] { "Status", "LastChangedAt" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_VendorId",
                table: "StockMovements",
                column: "VendorId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM HistoryEntries WHERE EntityType = 6 AND ActorId = 'system'");

            migrationBuilder.DropTable(
                name: "StockEntries");

            migrationBuilder.DropTable(
                name: "StockMovementLineCounts");

            migrationBuilder.DropTable(
                name: "StockMovementLocations");

            migrationBuilder.DropTable(
                name: "StockMovementLines");

            migrationBuilder.DropTable(
                name: "StockMovements");

            migrationBuilder.DropTable(
                name: "MovementReasons");

            migrationBuilder.DropTable(
                name: "StockLocations");
        }
    }
}
