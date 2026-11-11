using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kilian.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddReadIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Repair of data written by kilian-import before it set the effective time: finalized movements without an effective time take their finalization time,
            // and their ledger rows (stamped with the import time by the column default) take the movement's effective time. The app always
            // writes both together, so rows that already match are left alone.
            migrationBuilder.Sql("UPDATE StockMovements SET EffectiveAt = FinalizedAt WHERE Status = 2 AND EffectiveAt IS NULL");
            migrationBuilder.Sql(
                "UPDATE e SET e.EffectiveAt = m.EffectiveAt FROM StockEntries e JOIN StockMovements m ON m.Id = e.MovementId " +
                "WHERE m.EffectiveAt IS NOT NULL AND e.EffectiveAt <> m.EffectiveAt");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_Status_EffectiveAt_Id",
                table: "StockMovements");

            migrationBuilder.DropIndex(
                name: "IX_StockMovementLines_LocationId",
                table: "StockMovementLines");

            migrationBuilder.DropIndex(
                name: "IX_StockMovementLines_MovementId_ArticleId_LocationId",
                table: "StockMovementLines");

            migrationBuilder.DropIndex(
                name: "IX_StockEntries_ArticleId_LocationId",
                table: "StockEntries");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_Status_EffectiveAt_Id",
                table: "StockMovements",
                columns: new[] { "Status", "EffectiveAt", "Id" },
                descending: new[] { false, true, true })
                .Annotation("SqlServer:Include", new[] { "Type", "ReasonId", "VendorId", "SourceLocationId", "DestinationLocationId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_StockMovements_FinalizedHasEffectiveAt",
                table: "StockMovements",
                sql: "[Status] <> 2 OR [EffectiveAt] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovementLines_LocationId_MovementId",
                table: "StockMovementLines",
                columns: new[] { "LocationId", "MovementId" })
                .Annotation("SqlServer:Include", new[] { "Quantity" });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovementLines_MovementId_ArticleId_LocationId",
                table: "StockMovementLines",
                columns: new[] { "MovementId", "ArticleId", "LocationId" },
                unique: true)
                .Annotation("SqlServer:Include", new[] { "Quantity" });

            migrationBuilder.CreateIndex(
                name: "IX_StockEntries_ArticleId_LocationId",
                table: "StockEntries",
                columns: new[] { "ArticleId", "LocationId" })
                .Annotation("SqlServer:Include", new[] { "Delta", "MovementId", "EffectiveAt" });

            // The stock per article and location, kept by SQL Server on every ledger write (read with NOEXPAND, see KilianDbContext).
            migrationBuilder.Sql(
                """
                CREATE VIEW [dbo].[ArticleLocationStock] WITH SCHEMABINDING AS
                SELECT [ArticleId], [LocationId], SUM([Delta]) AS [Quantity], COUNT_BIG(*) AS [EntryCount]
                FROM [dbo].[StockEntries]
                GROUP BY [ArticleId], [LocationId]
                """);
            migrationBuilder.Sql("CREATE UNIQUE CLUSTERED INDEX [UX_ArticleLocationStock] ON [dbo].[ArticleLocationStock] ([ArticleId], [LocationId])");
            migrationBuilder.Sql("CREATE INDEX [IX_ArticleLocationStock_LocationId] ON [dbo].[ArticleLocationStock] ([LocationId]) INCLUDE ([Quantity])");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW [dbo].[ArticleLocationStock]");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_Status_EffectiveAt_Id",
                table: "StockMovements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_StockMovements_FinalizedHasEffectiveAt",
                table: "StockMovements");

            migrationBuilder.DropIndex(
                name: "IX_StockMovementLines_LocationId_MovementId",
                table: "StockMovementLines");

            migrationBuilder.DropIndex(
                name: "IX_StockMovementLines_MovementId_ArticleId_LocationId",
                table: "StockMovementLines");

            migrationBuilder.DropIndex(
                name: "IX_StockEntries_ArticleId_LocationId",
                table: "StockEntries");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_Status_EffectiveAt_Id",
                table: "StockMovements",
                columns: new[] { "Status", "EffectiveAt", "Id" },
                descending: new[] { false, true, true });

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
                name: "IX_StockEntries_ArticleId_LocationId",
                table: "StockEntries",
                columns: new[] { "ArticleId", "LocationId" })
                .Annotation("SqlServer:Include", new[] { "Delta" });
        }
    }
}
