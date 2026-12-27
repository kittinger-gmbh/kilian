using Kilian.Api.Data;
using Kilian.Import.Report;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Import.Target;

/// <summary>
/// <c>--clear-test-data</c> (FR-019a replacement): deletes every data row of the target inside the import transaction, before the
/// master data is written. Keeps <c>__EFMigrationsHistory</c> and what the migrations seed, the fixed movement reasons and the built-in
/// category "Kommissionsware" (<c>Category.CommissionId</c>), together with their history entries (entity types 6 and 3). All SQL is
/// constant; the order respects the foreign keys (the cycle between stock movements and inventory runs is cut by clearing
/// <c>StockMovements.InventoryRunId</c> first). Because it runs in the transaction, a trial rolls the deletion back.
/// </summary>
public static class TestDataCleaner
{
    /// <summary>Every table this cleaner deletes from: the login needs SELECT and DELETE on each (checked by <see cref="TargetPreconditions"/>).</summary>
    public static readonly IReadOnlyList<string> Tables =
    [
        "ReceiptPrints",
        "FiscalRequests",
        "FiscalReceipts",
        "RegisterFiscalStates",
        "FiscalOutages",
        "FiscalExports",
        "FiscalSettings",
        "FiscalConnectionStates",
        "CompanyProfile",
        "CompanyProfileVersions",
        "RegisterSaleTaxTotals",
        "RegisterSaleLines",
        "CardRefunds",
        "RegisterTransactions",
        "CustomerCardNumbers",
        "Customers",
        "DiscountLevels",
        "CardPayments",
        "RegisterStates",
        "RegisterDayClosings",
        "RegisterDays",
        "Registers",
        "CardTerminals",
        "InventoryBookingLineValuations",
        "InventoryBookingLines",
        "InventoryEntries",
        "StockMovementLineCounts",
        "StockMovementLines",
        "StockMovementLocations",
        "StockEntries",
        "InventoryRuns",
        "StockMovements",
        "MovementReasons",
        "PrintJobs",
        "PrinterStates",
        "PrinterCommands",
        "Printers",
        "HistoryEntries",
        "ArticleEans",
        "Articles",
        "Categories",
        "ProceedsAccounts",
        "TaxRates",
        "Vendors",
        "StockLocations",
    ];

    /// <summary>The kinds shown in the warning and the report, each with a constant count query (the column is named Value).</summary>
    private static readonly (string Kind, string Query)[] CountQueries =
    [
        ("Artikel", "SELECT COUNT(*) AS [Value] FROM [Articles]"),
        ("EANs", "SELECT COUNT(*) AS [Value] FROM [ArticleEans]"),
        ("Lieferanten", "SELECT COUNT(*) AS [Value] FROM [Vendors]"),
        ("Kategorien", "SELECT COUNT(*) AS [Value] FROM [Categories] WHERE [Id] <> '00000000-0000-7000-8000-000000000101'"),
        ("Steuersätze", "SELECT COUNT(*) AS [Value] FROM [TaxRates]"),
        ("Erlöskonten", "SELECT COUNT(*) AS [Value] FROM [ProceedsAccounts]"),
        ("Kassen", "SELECT COUNT(*) AS [Value] FROM [Registers]"),
        ("Kassabuchungen", "SELECT COUNT(*) AS [Value] FROM [RegisterTransactions]"),
        ("Lagerorte", "SELECT COUNT(*) AS [Value] FROM [StockLocations]"),
        ("Lagerbewegungen", "SELECT COUNT(*) AS [Value] FROM [StockMovements]"),
        ("Bestände", "SELECT COUNT(*) AS [Value] FROM [StockEntries]"),
        ("Bewegungsgründe (eigene)", "SELECT COUNT(*) AS [Value] FROM [MovementReasons] WHERE [FixedKind] IS NULL"),
        ("Inventuren", "SELECT COUNT(*) AS [Value] FROM [InventoryRuns]"),
        ("Etikettendrucke", "SELECT COUNT(*) AS [Value] FROM [PrintJobs]"),
        ("Verlaufseinträge", "SELECT COUNT(*) AS [Value] FROM [HistoryEntries] WHERE NOT ([EntityType] = 6 AND [EntityId] IN (SELECT [Id] FROM [MovementReasons] WHERE [FixedKind] IS NOT NULL)) AND NOT ([EntityType] = 3 AND [EntityId] = '00000000-0000-7000-8000-000000000101')"),
    ];

    /// <summary>The deletes, children before parents. Self references (categories, reverted movements) go in one statement each.</summary>
    private static readonly string[] Statements =
    [
        "DELETE FROM [ReceiptPrints]",
        "DELETE FROM [FiscalRequests]",
        "DELETE FROM [FiscalReceipts]",
        "DELETE FROM [RegisterFiscalStates]",
        "DELETE FROM [FiscalOutages]",
        "DELETE FROM [FiscalExports]",
        // Configuration rows (feature 012): the connection state of the cloud cashbox stays, like the fixed movement reasons; the company
        // profile goes (nothing references its versions any more), and the shared FinanzOnline step is reset.
        "DELETE FROM [CompanyProfile]",
        "DELETE FROM [CompanyProfileVersions]",
        "UPDATE [FiscalSettings] SET [ScuRegisteredAt] = NULL, [ScuRegisteredById] = NULL, [ScuRegisteredByName] = NULL",
        "DELETE FROM [RegisterSaleTaxTotals]",
        "DELETE FROM [RegisterSaleLines]",
        "UPDATE [RegisterTransactions] SET [CardRefundId] = NULL WHERE [CardRefundId] IS NOT NULL",
        "DELETE FROM [CardRefunds]",
        "DELETE FROM [RegisterTransactions]",
        "DELETE FROM [CustomerCardNumbers]",
        "DELETE FROM [Customers]",
        "DELETE FROM [DiscountLevels]",
        "DELETE FROM [CardPayments]",
        "DELETE FROM [RegisterStates]",
        "DELETE FROM [RegisterDayClosings]",
        "DELETE FROM [RegisterDays]",
        "DELETE FROM [Registers]",
        "DELETE FROM [CardTerminals]",
        "DELETE FROM [InventoryBookingLineValuations]",
        "DELETE FROM [InventoryBookingLines]",
        "DELETE FROM [InventoryEntries]",
        "DELETE FROM [StockMovementLineCounts]",
        "DELETE FROM [StockMovementLines]",
        "DELETE FROM [StockMovementLocations]",
        "DELETE FROM [StockEntries]",
        "UPDATE [StockMovements] SET [InventoryRunId] = NULL WHERE [InventoryRunId] IS NOT NULL",
        "DELETE FROM [InventoryRuns]",
        "DELETE FROM [StockMovements]",
        "DELETE FROM [MovementReasons] WHERE [FixedKind] IS NULL",
        "DELETE FROM [PrintJobs]",
        "DELETE FROM [PrinterStates]",
        "DELETE FROM [PrinterCommands]",
        "DELETE FROM [Printers]",
        "DELETE FROM [HistoryEntries] WHERE NOT ([EntityType] = 6 AND [EntityId] IN (SELECT [Id] FROM [MovementReasons] WHERE [FixedKind] IS NOT NULL)) AND NOT ([EntityType] = 3 AND [EntityId] = '00000000-0000-7000-8000-000000000101')",
        "DELETE FROM [ArticleEans]",
        "DELETE FROM [Articles]",
        "DELETE FROM [Categories] WHERE [Id] <> '00000000-0000-7000-8000-000000000101'",
        "DELETE FROM [ProceedsAccounts]",
        "DELETE FROM [TaxRates]",
        "DELETE FROM [Vendors]",
        "DELETE FROM [StockLocations]",
    ];

    /// <summary>Counts what <see cref="ClearAsync"/> would delete, per kind, only the kinds that have rows.</summary>
    /// <param name="context">A context with the open import transaction.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    public static async Task<IReadOnlyList<ClearedKind>> CountAsync(KilianDbContext context, CancellationToken cancellationToken)
    {
        var counts = new List<ClearedKind>();
        foreach (var (kind, query) in CountQueries)
        {
            var count = await context.Database.SqlQueryRaw<int>(query).SingleAsync(cancellationToken);
            if (count > 0)
            {
                counts.Add(new ClearedKind(kind, count));
            }
        }

        return counts;
    }

    /// <summary>Deletes every data row (not the migration history, not what the migrations seed).</summary>
    /// <param name="context">A context with the open import transaction.</param>
    /// <param name="cancellationToken">Cancels the statements.</param>
    public static async Task ClearAsync(KilianDbContext context, CancellationToken cancellationToken)
    {
        foreach (var statement in Statements)
        {
            await context.Database.ExecuteSqlRawAsync(statement, cancellationToken);
        }
    }
}
