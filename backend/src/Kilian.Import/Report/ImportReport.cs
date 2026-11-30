using Kilian.Import.Checks;

namespace Kilian.Import.Report;

/// <summary>Read / imported / merged / not imported counts of one kind (for example Lieferanten).</summary>
/// <param name="Kind">The kind's name as shown in the report.</param>
/// <param name="Read">Rows read from the old database.</param>
/// <param name="Imported">Records created in kilian.</param>
/// <param name="Merged">Old rows that were merged into another record.</param>
/// <param name="NotImported">Old rows that were not imported (no use in kilian).</param>
public sealed record KindCount(string Kind, int Read, int Imported, int Merged, int NotImported);

/// <summary>How many movement rows fell into each classification (research R8).</summary>
public sealed record MovementCounts(int Deliveries, int Transfers, int SalesCorrections, int LegacyCorrections, int Skipped);

/// <summary>The verification after the write: empty lists mean OK.</summary>
/// <param name="CountDeviations">Differences in the number of records per kind.</param>
/// <param name="StockDeviations">Differences in the stock per article and location.</param>
public sealed record Verification(IReadOnlyList<string> CountDeviations, IReadOnlyList<string> StockDeviations);

/// <summary>Rows of one kind that <c>--clear-test-data</c> deletes from the target.</summary>
/// <param name="Kind">The kind's German name, for example Artikel.</param>
/// <param name="Count">How many rows the target had.</param>
public sealed record ClearedKind(string Kind, int Count);

/// <summary>What <c>--clear-test-data</c> found in the target before the import.</summary>
/// <param name="Kinds">The kinds that had rows, with their counts; empty when the target had no data.</param>
/// <param name="Committed">True when the deletion was committed (import); false when it was rolled back (trial or failure).</param>
public sealed record ClearedTestData(IReadOnlyList<ClearedKind> Kinds, bool Committed);

/// <summary>
/// Everything the report shows for one run (contracts/cli.md, "Report"). It holds no connection string, token or password: the target
/// is reduced to server and database by <see cref="ReportTarget.From"/>.
/// </summary>
/// <param name="Mode">Trial or import.</param>
/// <param name="Started">Start of the run.</param>
/// <param name="Finished">End of the run.</param>
/// <param name="Outcome">The German outcome line, for example "Probelauf beendet (zurückgerollt)".</param>
/// <param name="BackupFileName">The name of the backup file only, without its folder.</param>
/// <param name="Target">The target server and database, if the run got that far.</param>
/// <param name="Findings">All findings of the run.</param>
/// <param name="Counts">Counts per kind; empty when the run did not reach the write.</param>
/// <param name="Movements">Movement classification counts; null when not computed.</param>
/// <param name="Verification">The verification result; null when it did not run.</param>
/// <param name="ClearedTestData">The data <c>--clear-test-data</c> removed or would have removed; null without the flag or before it ran.</param>
public sealed record ImportReport(
    ImportMode Mode,
    DateTimeOffset Started,
    DateTimeOffset Finished,
    string Outcome,
    string BackupFileName,
    ReportTarget? Target,
    IReadOnlyList<Finding> Findings,
    IReadOnlyList<KindCount> Counts,
    MovementCounts? Movements,
    Verification? Verification,
    ClearedTestData? ClearedTestData = null);
