using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kilian.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLabelPrinting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "ArticleEanOrder");

            // EF has no API for the cache option. Without NO CACHE a restart of SQL Server would skip numbers in blocks.
            migrationBuilder.Sql("ALTER SEQUENCE [ArticleEanOrder] NO CACHE;");

            // The column starts nullable so that the backfill below can number the existing rows in history order; it gets its
            // NOT NULL and its default (the sequence) afterwards.
            migrationBuilder.AddColumn<long>(
                name: "AddedOrder",
                table: "ArticleEans",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsMain",
                table: "ArticleEans",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Backfill (FR-005, data-model.md): rank every EAN by the earliest history entry of its article that added it (OccurredAt, entry Id,
            // array index); EANs without such an entry rank after all others, by value. Number them in that order from the sequence, so that
            // new EANs continue above, and mark the lowest number per article as the main EAN.
            migrationBuilder.Sql("""
                SELECT e.Ean,
                       ROW_NUMBER() OVER (
                           ORDER BY CASE WHEN f.Ean IS NULL THEN 1 ELSE 0 END, f.OccurredAt, f.EntryId, f.Idx, e.Ean) AS Rnk
                INTO #Ranked
                FROM [ArticleEans] e
                LEFT JOIN (
                    SELECT h.EntityId AS ArticleId,
                           JSON_VALUE(j.[value], '$.new.ean') AS Ean,
                           h.OccurredAt AS OccurredAt,
                           h.Id AS EntryId,
                           CAST(j.[key] AS int) AS Idx,
                           ROW_NUMBER() OVER (
                               PARTITION BY h.EntityId, JSON_VALUE(j.[value], '$.new.ean')
                               ORDER BY h.OccurredAt, h.Id, CAST(j.[key] AS int)) AS Pos
                    FROM [HistoryEntries] h
                    CROSS APPLY OPENJSON(h.[Changes]) j
                    WHERE h.EntityType = 4
                      AND JSON_VALUE(j.[value], '$.field') = 'ean'
                      AND JSON_VALUE(j.[value], '$.new.ean') IS NOT NULL
                ) f ON f.ArticleId = e.ArticleId AND f.Ean = e.Ean AND f.Pos = 1;

                SELECT Ean, NEXT VALUE FOR [ArticleEanOrder] OVER (ORDER BY Rnk) AS AddedOrder
                INTO #Numbered
                FROM #Ranked;

                UPDATE e SET AddedOrder = n.AddedOrder
                FROM [ArticleEans] e
                JOIN #Numbered n ON n.Ean = e.Ean;

                UPDATE e SET IsMain = 1
                FROM [ArticleEans] e
                WHERE e.AddedOrder = (SELECT MIN(o.AddedOrder) FROM [ArticleEans] o WHERE o.ArticleId = e.ArticleId);

                DROP TABLE #Numbered;
                DROP TABLE #Ranked;
                """);

            migrationBuilder.AlterColumn<long>(
                name: "AddedOrder",
                table: "ArticleEans",
                type: "bigint",
                nullable: false,
                defaultValueSql: "NEXT VALUE FOR ArticleEanOrder",
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.CreateTable(
                name: "LabelPrintJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Items = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ItemsHash = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    ArticleCount = table.Column<int>(type: "int", nullable: false),
                    LabelCount = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    Reason = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: true),
                    FetchedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LabelPrintJobs", x => x.Id);
                    table.CheckConstraint("CK_LabelPrintJobs_ArticleCount", "[ArticleCount] BETWEEN 1 AND 500");
                    table.CheckConstraint("CK_LabelPrintJobs_LabelCount", "[LabelCount] BETWEEN 1 AND 25000");
                    table.CheckConstraint("CK_LabelPrintJobs_Status", "[Status] BETWEEN 0 AND 4");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ArticleEans_ArticleId_AddedOrder",
                table: "ArticleEans",
                columns: new[] { "ArticleId", "AddedOrder" });

            migrationBuilder.CreateIndex(
                name: "UX_ArticleEans_OneMain",
                table: "ArticleEans",
                column: "ArticleId",
                unique: true,
                filter: "[IsMain] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_LabelPrintJobs_CreatedAt",
                table: "LabelPrintJobs",
                column: "CreatedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LabelPrintJobs");

            migrationBuilder.DropIndex(
                name: "IX_ArticleEans_ArticleId_AddedOrder",
                table: "ArticleEans");

            migrationBuilder.DropIndex(
                name: "UX_ArticleEans_OneMain",
                table: "ArticleEans");

            migrationBuilder.DropColumn(
                name: "AddedOrder",
                table: "ArticleEans");

            migrationBuilder.DropColumn(
                name: "IsMain",
                table: "ArticleEans");

            migrationBuilder.DropSequence(
                name: "ArticleEanOrder");
        }
    }
}
