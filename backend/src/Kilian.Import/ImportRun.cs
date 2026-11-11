using Kilian.Api.Data;
using Kilian.Import.Checks;
using Kilian.Import.Cli;
using Kilian.Import.Legacy;
using Kilian.Import.Mapping;
using Kilian.Import.Report;
using Kilian.Import.Target;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ArticleChecks = Kilian.Import.Checks.Checks;

namespace Kilian.Import;

/// <summary>The names of the phases of a run, as passed to <see cref="ImportRunSetup.AfterPhase"/> and shown in the console.</summary>
public static class ImportPhases
{
    /// <summary>Target checks: migrations, rights, empty target.</summary>
    public const string Preconditions = "preconditions";

    /// <summary>Deletion of the existing data (<c>--clear-test-data</c>), inside the transaction.</summary>
    public const string Clear = "clear";

    /// <summary>Restore of the backup on the staging server.</summary>
    public const string Restore = "restore";

    /// <summary>Reading the restored legacy database.</summary>
    public const string Read = "read";

    /// <summary>Data checks.</summary>
    public const string Checks = "checks";

    /// <summary>Operator questions.</summary>
    public const string Questions = "questions";

    /// <summary>Writes into the target, inside the one transaction.</summary>
    public const string Write = "write";

    /// <summary>Verification of what was written, inside the transaction.</summary>
    public const string Verify = "verify";
}

/// <summary>What a run is asked to do.</summary>
/// <param name="Mode">Trial (rolled back) or import (committed).</param>
/// <param name="BackupPath">The path of the <c>.bak</c> as the staging server sees it.</param>
/// <param name="ReportPath">The report file to write.</param>
/// <param name="VendorFactors">Pre-given answers for vendor merges with differing factors.</param>
/// <param name="ClearTestData"><c>--clear-test-data</c>: delete all existing data in the write transaction instead of requiring an empty target.</param>
/// <param name="SkipBlockedArticles"><c>--skip-blocked-articles</c>: leave out articles with blocking findings and import the rest.</param>
public sealed record ImportRunOptions(
    ImportMode Mode,
    string BackupPath,
    string ReportPath,
    IReadOnlyList<VendorFactorAnswer> VendorFactors,
    bool ClearTestData = false,
    bool SkipBlockedArticles = false);

/// <summary>
/// Everything a run needs. The staging provider is called only after the target checks passed, so the embedded SQL Server is
/// not started for a refused run.
/// </summary>
/// <param name="Options">What to do.</param>
/// <param name="StagingConnectionProvider">Gives the connection string of the staging server (the initial catalog is ignored).</param>
/// <param name="TargetConnectionString">The connection string of the target database; never printed or reported.</param>
/// <param name="Console">Receives one progress line per phase.</param>
public sealed record ImportRunSetup(
    ImportRunOptions Options,
    Func<CancellationToken, Task<string>> StagingConnectionProvider,
    string TargetConnectionString,
    TextWriter Console)
{
    /// <summary>
    /// Asks the operator for the factor of a vendor merge when no pre-given answer matches (contracts/cli.md). Null means there is no
    /// terminal: such a question ends the run with exit code 5.
    /// </summary>
    public IVendorFactorAsker? VendorFactorAsker { get; init; }

    /// <summary>
    /// Test hook for failure injection: called with the phase name after each phase. The write and verify phases run inside the
    /// transaction and get its context; the other phases get null.
    /// </summary>
    public Func<string, KilianDbContext?, Task>? AfterPhase { get; init; }

    /// <summary>Test hook: called with the name of the restored copy right after the restore, so a test can check it is dropped.</summary>
    public Action<string>? AfterRestore { get; init; }

    /// <summary>
    /// Configures every connection to the target, for example with the Azure access token callback (<c>AzureSignIn.ConfigureSql</c>).
    /// Null for a local target with credentials in the connection string.
    /// </summary>
    public Action<SqlConnection>? ConfigureTargetConnection { get; init; }
}

/// <summary>The outcome of a run.</summary>
/// <param name="ExitCode">The process exit code (<see cref="ExitCodes"/>).</param>
/// <param name="ReportPath">The report file; it exists unless writing it failed.</param>
public sealed record ImportRunResult(int ExitCode, string ReportPath);

/// <summary>
/// One run of trial or import (research R4): preconditions, restore, read, checks, questions, then one transaction with write and
/// verify, committed for an import and rolled back for a trial. The restored copy is dropped and the report written however the
/// run ends.
/// </summary>
public static class ImportRun
{
    /// <summary>Runs the phases.</summary>
    /// <param name="setup">What to run against what.</param>
    /// <param name="cancellationToken">Cancels the run (exit code 5).</param>
    /// <returns>The exit code and the report path.</returns>
    public static async Task<ImportRunResult> ExecuteAsync(ImportRunSetup setup, CancellationToken cancellationToken = default)
    {
        var options = setup.Options;
        var started = DateTimeOffset.Now;
        var findings = new Findings();
        var state = new RunState();
        var exitCode = ExitCodes.Failure;
        var outcome = "Fehlgeschlagen";

        try
        {
            (exitCode, outcome) = await RunPhasesAsync(setup, findings, state, cancellationToken);
            if (exitCode == ExitCodes.Ok && state.SkippedArticles > 0)
            {
                outcome += $" ({state.SkippedArticles} Artikel mit blockierenden Befunden übersprungen)";
            }
        }
        catch (LegacyPreconditionException exception)
        {
            exitCode = ExitCodes.Precondition;
            outcome = "Abgelehnt: " + exception.Message;
            findings.Add(new Finding(FindingSeverity.Blocking, "legacySchema", [], null, null, exception.Message));
        }
        catch (Exception exception) when (cancellationToken.IsCancellationRequested || exception is OperationCanceledException)
        {
            exitCode = ExitCodes.Cancelled;
            outcome = "Abgebrochen";
        }
        catch (Exception exception)
        {
            exitCode = ExitCodes.Failure;
            var message = Redact(exception, setup);
            outcome = "Fehlgeschlagen (zurückgerollt): " + message;
            setup.Console.WriteLine("Fehler: " + message);
        }

        var finished = DateTimeOffset.Now;
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(options.ReportPath));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await ReportWriter.WriteAsync(
                new ImportReport(
                    options.Mode,
                    started,
                    finished,
                    outcome,
                    Path.GetFileName(options.BackupPath),
                    ReportTarget.From(setup.TargetConnectionString),
                    findings.All,
                    state.Counts,
                    state.Movements,
                    state.Verification,
                    state.Cleared),
                options.ReportPath,
                CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            setup.Console.WriteLine("Der Bericht konnte nicht geschrieben werden: " + exception.Message);
        }

        var blocking = findings.All.Count(finding => finding.Severity == FindingSeverity.Blocking);
        var warnings = findings.All.Count(finding => finding.Severity == FindingSeverity.Warning);
        var skipped = state.SkippedArticles;
        setup.Console.WriteLine(
            skipped > 0
                ? $"Befunde: {blocking} blockierend, {warnings} Warnungen, {skipped} Artikel übersprungen"
                : $"Befunde: {blocking} blockierend, {warnings} Warnungen");
        setup.Console.WriteLine("Bericht: " + options.ReportPath);
        setup.Console.WriteLine("Ergebnis: " + outcome);
        return new ImportRunResult(exitCode, options.ReportPath);
    }

    private static async Task<(int ExitCode, string Outcome)> RunPhasesAsync(
        ImportRunSetup setup,
        Findings findings,
        RunState state,
        CancellationToken cancellationToken)
    {
        var options = setup.Options;

        Progress(setup, state, 1, "Prüfe das Ziel");
        var refusals = await TargetPreconditions.CheckAsync(setup.TargetConnectionString, cancellationToken, setup.ConfigureTargetConnection, options.ClearTestData);
        if (refusals.Count > 0)
        {
            foreach (var refusal in refusals)
            {
                findings.Add(new Finding(FindingSeverity.Blocking, "targetPrecondition", [], null, null, refusal));
                setup.Console.WriteLine(refusal);
            }

            return (ExitCodes.Precondition, "Abgelehnt: das Ziel ist nicht bereit. Nichts geschrieben.");
        }

        await AfterPhaseAsync(setup, ImportPhases.Preconditions, null);

        Progress(setup, state, 2, "Stelle die Sicherung wieder her");
        var staging = await setup.StagingConnectionProvider(cancellationToken);
        await using var restore = await LegacyRestore.RestoreAsync(staging, options.BackupPath, cancellationToken);
        setup.AfterRestore?.Invoke(restore.DatabaseName);
        await AfterPhaseAsync(setup, ImportPhases.Restore, null);

        Progress(setup, state, 3, "Lese die alte Datenbank");
        var legacy = await LegacyReader.ReadAsync(restore.ConnectionString, cancellationToken);
        if (options.SkipBlockedArticles)
        {
            // The remaining data is checked like a complete export, so everything else (vendors, categories, movements) still blocks.
            var skipping = ArticleSkipping.Apply(legacy, findings);
            legacy = skipping.Data;
            state.SkippedArticles = skipping.SkippedArticleIds.Count;
        }

        await AfterPhaseAsync(setup, ImportPhases.Read, null);

        // Checks run to the end (research R6, R7): article rules on every old article before the merges, then the merges and EANs. No
        // question is asked yet; a refused pre-given answer ends the run with exit code 2 before the blocking decision.
        Progress(setup, state, 4, "Prüfe die alten Daten");
        ArticleChecks.RunArticleChecks(legacy, findings);
        ArticleChecks.RunTextChecks(legacy, findings);
        var vendors = VendorMerge.Merge(legacy.Vendors, legacy.Articles, findings);
        var answerErrors = VendorMerge.CheckAnswers(vendors, options.VendorFactors, findings);
        var groups = ArticleMerge.Merge(legacy.Articles, vendors, findings);
        EanChecks.Run(legacy.Articles, ArticleMerge.GroupOfArticle(groups), findings);

        // Bookkeeping places must carry the labels this import knows (precondition, research R10); movement rows are classified (R8) and
        // their quantities checked (valueOutOfRange).
        BookkeepingPlaces.VerifyLabels(legacy.Locations);
        MovementChecks.Run(legacy.Movements, findings);
        var rows = MovementClassifier.ClassifyAll(legacy.Movements);
        MovementChecks.RunArticles(rows, legacy.Articles.Select(article => article.OldId).ToHashSet(), findings);
        state.Movements = CountMovements(rows);

        if (answerErrors.Count > 0)
        {
            return (ExitCodes.Precondition, "Abgelehnt: " + string.Join(" ", answerErrors) + " Nichts geschrieben.");
        }

        await AfterPhaseAsync(setup, ImportPhases.Checks, null);
        if (findings.HasBlocking)
        {
            // A blocked run still shows the plan and the movement grouping (research R6): the pre-given answers are applied and recorded,
            // open questions are only noted, nothing is asked and nothing is written.
            var previewVendors = VendorMerge.ApplyAnswers(vendors, options.VendorFactors, findings);
            var preview = MasterDataPlan.Build(legacy, previewVendors, groups, rows, findings);
            state.Counts = preview.Counts;
            MovementGrouping.Group(rows, preview, findings, skipUnplanned: true);
            return (ExitCodes.Blocked, "Blockiert: nichts geschrieben.");
        }

        // Questions are asked only now that no blocking finding exists (research R6, data-model "Run state").
        Progress(setup, state, 5, "Kläre offene Fragen");
        var resolved = VendorMerge.Resolve(vendors, options.VendorFactors, setup.VendorFactorAsker, findings);
        if (resolved.Cancelled)
        {
            return (ExitCodes.Cancelled, "Abgebrochen: die Frage zum Kalkulationsfaktor wurde nicht beantwortet. Nichts geschrieben.");
        }

        await AfterPhaseAsync(setup, ImportPhases.Questions, null);
        var plan = MasterDataPlan.Build(legacy, resolved, groups, rows, findings);
        state.Counts = plan.Counts;
        var movements = MovementGrouping.Group(rows, plan, findings);

        Progress(setup, state, 6, "Schreibe in das Ziel");
        await using var targetConnection = TargetConnection.Create(setup.TargetConnectionString, setup.ConfigureTargetConnection);
        var dbOptions = new DbContextOptionsBuilder<KilianDbContext>()
            .UseSqlServer(targetConnection, sql => sql.CommandTimeout(600))
            .Options;
        await using var context = new KilianDbContext(dbOptions);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        if (options.ClearTestData)
        {
            var existing = await TestDataCleaner.CountAsync(context, cancellationToken);
            state.Cleared = new ClearedTestData(existing, Committed: false);
            setup.Console.WriteLine(ClearWarning(existing, options.Mode));
            await TestDataCleaner.ClearAsync(context, cancellationToken);
            await AfterPhaseAsync(setup, ImportPhases.Clear, context);
        }

        var importedAt = DateTimeOffset.UtcNow;
        await MasterDataWriter.WriteAsync(plan, context, importedAt, cancellationToken, text => Detail(setup, state, text));
        await MovementWriter.WriteAsync(plan, movements.Movements, context, importedAt, cancellationToken, text => Detail(setup, state, text));
        await AfterPhaseAsync(setup, ImportPhases.Write, context);

        Progress(setup, state, 7, "Prüfe das Ergebnis");
        var countDeviations = await TargetVerification.CountDeviationsAsync(plan, context, cancellationToken);
        var stockDeviations = await TargetVerification.StockDeviationsAsync(plan, rows, context, cancellationToken);
        state.Verification = new Verification(countDeviations, stockDeviations);
        await AfterPhaseAsync(setup, ImportPhases.Verify, context);

        if (countDeviations.Count > 0 || stockDeviations.Count > 0)
        {
            Progress(setup, state, 8, "Rolle die Übernahme zurück");
            await transaction.RollbackAsync(cancellationToken);
            return (ExitCodes.Failure, "Fehlgeschlagen (zurückgerollt): die Prüfung hat Abweichungen ergeben.");
        }

        if (options.Mode == ImportMode.Import)
        {
            Progress(setup, state, 8, "Schließe die Übernahme ab");
            await transaction.CommitAsync(cancellationToken);
            if (state.Cleared is not null)
            {
                state.Cleared = state.Cleared with { Committed = true };
            }

            return (ExitCodes.Ok, "Übernahme abgeschlossen");
        }

        Progress(setup, state, 8, "Rolle den Probelauf zurück");
        await transaction.RollbackAsync(cancellationToken);
        return (ExitCodes.Ok, "Probelauf beendet (zurückgerollt)");
    }

    /// <summary>The classification counts of the old movement rows (research R8), shown in the report.</summary>
    private static MovementCounts CountMovements(IReadOnlyList<MovementRowClass> rows) => new(
        Deliveries: rows.Count(row => row.Kind == MovementRowKind.Delivery),
        Transfers: rows.Count(row => row.Kind == MovementRowKind.Transfer),
        SalesCorrections: rows.Count(row => row.Kind == MovementRowKind.Correction && row.Reason == MovementReasonKey.Sale),
        LegacyCorrections: rows.Count(row => row.Kind == MovementRowKind.Correction && row.Reason == MovementReasonKey.LegacyCorrection),
        Skipped: rows.Count(row => row.Kind == MovementRowKind.Skipped));

    /// <summary>The loud warning of <c>--clear-test-data</c>, with the number of rows per kind.</summary>
    private static string ClearWarning(IReadOnlyList<ClearedKind> existing, ImportMode mode)
    {
        var what = existing.Count == 0
            ? "Das Ziel enthält keine Daten."
            : string.Join(", ", existing.Select(kind => $"{kind.Kind} {ReportFormat.Count(kind.Count)}"));
        var consequence = mode == ImportMode.Import
            ? "Sie werden mit der Übernahme endgültig gelöscht."
            : "Im Probelauf wird das zurückgerollt.";
        return $"ACHTUNG: --clear-test-data löscht alle vorhandenen Daten im Ziel: {what}. {consequence}";
    }

    private static void Progress(ImportRunSetup setup, RunState state, int step, string text) =>
        setup.Console.WriteLine($"[{step}/8] {text} … (nach {Elapsed(state.Clock.Elapsed)})");

    /// <summary>The time since the start as <c>m:ss</c>, or <c>h:mm:ss</c> after an hour.</summary>
    internal static string Elapsed(TimeSpan time) =>
        time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{(int)time.TotalMinutes}:{time.Seconds:00}";

    private static void Detail(ImportRunSetup setup, RunState state, string text) =>
        setup.Console.WriteLine($"      {text} ({Elapsed(state.Clock.Elapsed)})");

    private static Task AfterPhaseAsync(ImportRunSetup setup, string phase, KilianDbContext? context) =>
        setup.AfterPhase is null ? Task.CompletedTask : setup.AfterPhase(phase, context);

    /// <summary>The exception text with any connection string or password removed.</summary>
    private static string Redact(Exception exception, ImportRunSetup setup)
    {
        var text = exception.Message;
        foreach (var secret in Secrets(setup.TargetConnectionString))
        {
            text = text.Replace(secret, "***", StringComparison.Ordinal);
        }

        return text;
    }

    private static IEnumerable<string> Secrets(string connectionString)
    {
        yield return connectionString;
        string? password = null;
        try
        {
            password = new SqlConnectionStringBuilder(connectionString).Password;
        }
        catch (ArgumentException)
        {
            // An unparsable string is replaced as a whole above.
        }

        if (!string.IsNullOrEmpty(password))
        {
            yield return password;
        }
    }

    /// <summary>What the report needs from the phases: the counts once the plan exists, the verification once it ran.</summary>
    private sealed class RunState
    {
        public IReadOnlyList<KindCount> Counts { get; set; } = [];

        public MovementCounts? Movements { get; set; }

        public Verification? Verification { get; set; }

        public ClearedTestData? Cleared { get; set; }

        public int SkippedArticles { get; set; }

        /// <summary>Runs from the start of the run; shown in the progress lines.</summary>
        public System.Diagnostics.Stopwatch Clock { get; } = System.Diagnostics.Stopwatch.StartNew();
    }
}
