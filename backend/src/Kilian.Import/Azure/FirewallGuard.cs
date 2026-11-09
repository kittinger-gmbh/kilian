using System.Net;
using System.Text.Json;
using Azure;
using Kilian.Import.Cli;

namespace Kilian.Import.Azure;

/// <summary>The firewall rules saved before the run (FR-020b). JSON shape: <c>{ "savedAt": …, "rules": [ { "name", "startIp", "endIp" } ] }</c>.</summary>
/// <param name="SavedAt">When the snapshot was taken.</param>
/// <param name="Rules">Every rule of the server at that time.</param>
public sealed record FirewallSnapshot(DateTimeOffset SavedAt, IReadOnlyList<FirewallRule> Rules);

/// <summary>
/// Guards the firewall of an Azure SQL target during a run (research R3, FR-020b): saves the rules to a snapshot file before any change,
/// adds the rule <c>kilian-import-&lt;yyyyMMddHHmmss&gt;</c> for the client IP, runs the import and restores the snapshot afterwards.
/// </summary>
public static class FirewallGuard
{
    private const string PermissionMessage =
        "Die Firewall-Regeln des Servers dürfen nicht gelesen oder geändert werden: fehlende Berechtigung Microsoft.Sql/servers/firewallRules/write";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>The name of the rule added for the client IP of a run started at <paramref name="now"/>.</summary>
    /// <param name="now">The start of the run.</param>
    public static string RuleNameFor(DateTimeOffset now) => "kilian-import-" + now.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Lists the rules, writes the snapshot file (before any change), then adds the rule for <paramref name="clientIp"/>.
    /// A refused list or create (403, <see cref="UnauthorizedAccessException"/>) throws <see cref="FirewallPermissionException"/>.
    /// </summary>
    /// <param name="store">The rules of the server.</param>
    /// <param name="snapshotPath">The snapshot file to write.</param>
    /// <param name="clientIp">The address to allow.</param>
    /// <param name="now">The start of the run (names the rule).</param>
    /// <param name="console">Receives "Firewall-Regel … angelegt".</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <param name="onSnapshotWritten">Called once the snapshot file is written; from then on the server may have changed and needs a restore.</param>
    public static async Task<FirewallSnapshot> OpenAsync(
        IFirewallRuleStore store,
        string snapshotPath,
        IPAddress clientIp,
        DateTimeOffset now,
        TextWriter console,
        CancellationToken cancellationToken,
        Action? onSnapshotWritten = null)
    {
        IReadOnlyList<FirewallRule> rules;
        try
        {
            rules = await store.ListAsync(cancellationToken);
        }
        catch (Exception exception) when (IsRefused(exception))
        {
            throw new FirewallPermissionException(PermissionMessage);
        }

        var snapshot = new FirewallSnapshot(now, rules);
        await File.WriteAllTextAsync(snapshotPath, JsonSerializer.Serialize(snapshot, Json), cancellationToken);
        onSnapshotWritten?.Invoke();

        var rule = new FirewallRule(RuleNameFor(now), clientIp.ToString(), clientIp.ToString());
        try
        {
            await store.CreateOrUpdateAsync(rule, cancellationToken);
        }
        catch (Exception exception) when (IsRefused(exception))
        {
            throw new FirewallPermissionException(PermissionMessage);
        }

        await console.WriteLineAsync($"Firewall-Regel {rule.Name} angelegt");
        return snapshot;
    }

    /// <summary>
    /// Makes the store equal to the snapshot: deletes rules that are not in it, recreates missing ones and resets changed ones.
    /// Throws when a call fails.
    /// </summary>
    /// <param name="store">The rules of the server.</param>
    /// <param name="snapshot">The rules to restore.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public static async Task RestoreAsync(IFirewallRuleStore store, FirewallSnapshot snapshot, CancellationToken cancellationToken)
    {
        var current = await store.ListAsync(cancellationToken);
        var wanted = snapshot.Rules.ToDictionary(rule => rule.Name, StringComparer.Ordinal);

        foreach (var rule in current.Where(rule => !wanted.ContainsKey(rule.Name)))
        {
            await store.DeleteAsync(rule.Name, cancellationToken);
        }

        var existing = current.ToDictionary(rule => rule.Name, StringComparer.Ordinal);
        foreach (var rule in snapshot.Rules)
        {
            if (!existing.TryGetValue(rule.Name, out var now) || now != rule)
            {
                await store.CreateOrUpdateAsync(rule, cancellationToken);
            }
        }
    }

    /// <summary>Restores the store from a snapshot file (<c>restore-firewall --snapshot</c>). Returns the exit code of the command.</summary>
    /// <param name="store">The rules of the server.</param>
    /// <param name="snapshotPath">The snapshot file written by an earlier run.</param>
    /// <param name="console">Receives the outcome.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public static async Task<int> RestoreFromFileAsync(IFirewallRuleStore store, string snapshotPath, TextWriter console, CancellationToken cancellationToken)
    {
        FirewallSnapshot? snapshot;
        try
        {
            snapshot = JsonSerializer.Deserialize<FirewallSnapshot>(await File.ReadAllTextAsync(snapshotPath, cancellationToken), Json);
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            await console.WriteLineAsync($"Die Snapshot-Datei {snapshotPath} ist nicht lesbar: {exception.Message}");
            return ExitCodes.Precondition;
        }

        if (snapshot?.Rules is null)
        {
            await console.WriteLineAsync($"Die Snapshot-Datei {snapshotPath} enthält keine Firewall-Regeln.");
            return ExitCodes.Precondition;
        }

        try
        {
            await RestoreAsync(store, snapshot, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await console.WriteLineAsync($"Die Firewall-Regeln konnten nicht wiederhergestellt werden: {exception.Message}");
            return ExitCodes.FirewallRestoreFailed;
        }

        await console.WriteLineAsync("Firewall-Regeln wiederhergestellt");
        return ExitCodes.Ok;
    }

    /// <summary>
    /// Runs <paramref name="run"/> between <see cref="OpenAsync"/> and the restore. The restore runs in a finally (after success, failure,
    /// blocking findings and cancellation). A refused permission returns exit code 2 without running <paramref name="run"/>. A failed
    /// restore returns exit code 4, which wins over every other code; then the console and <paramref name="reportPath"/> (appended) name
    /// the snapshot file and the <c>restore-firewall</c> command.
    /// </summary>
    /// <param name="store">The rules of the server.</param>
    /// <param name="snapshotPath">The snapshot file, next to the report.</param>
    /// <param name="reportPath">The report written by the run; a section is appended after a failed restore.</param>
    /// <param name="clientIp">The address to allow.</param>
    /// <param name="now">The start of the run.</param>
    /// <param name="run">The import; returns its exit code.</param>
    /// <param name="console">Receives progress and the restore outcome.</param>
    /// <param name="cancellationToken">Cancels the run; the restore still runs.</param>
    /// <remarks>A failure while adding the rule (after the snapshot) also runs the restore; the run is then not started and the code is 3, or 4 if the restore failed.</remarks>
    public static async Task<int> RunGuardedAsync(
        IFirewallRuleStore store,
        string snapshotPath,
        string reportPath,
        IPAddress clientIp,
        DateTimeOffset now,
        Func<CancellationToken, Task<int>> run,
        TextWriter console,
        CancellationToken cancellationToken)
    {
        var snapshotWritten = false;
        try
        {
            await OpenAsync(store, snapshotPath, clientIp, now, console, cancellationToken, () => snapshotWritten = true);
        }
        catch (FirewallPermissionException exception)
        {
            await console.WriteLineAsync(exception.Message);
            return ExitCodes.Precondition;
        }
        catch (Exception exception)
        {
            // The rule may be half applied after the snapshot was written: restore before returning (FR-020b).
            await console.WriteLineAsync($"Die Firewall-Regel konnte nicht angelegt werden: {exception.Message}");
            var openExitCode = exception is OperationCanceledException ? ExitCodes.Cancelled : ExitCodes.Failure;
            if (!snapshotWritten)
            {
                return openExitCode;
            }

            return await TryRestoreAsync(store, snapshotPath, reportPath, console) ? openExitCode : ExitCodes.FirewallRestoreFailed;
        }

        var exitCode = ExitCodes.Failure;
        try
        {
            exitCode = await run(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            exitCode = ExitCodes.Cancelled;
        }
        finally
        {
            var restored = await TryRestoreAsync(store, snapshotPath, reportPath, console);
            if (!restored)
            {
                exitCode = ExitCodes.FirewallRestoreFailed;
            }
        }

        return exitCode;
    }

    private static async Task<bool> TryRestoreAsync(IFirewallRuleStore store, string snapshotPath, string reportPath, TextWriter console)
    {
        var restoreExit = await RestoreFromFileAsync(store, snapshotPath, console, CancellationToken.None);
        if (restoreExit == ExitCodes.Ok)
        {
            return true;
        }

        var warning = $"""
            ACHTUNG: Die Firewall-Regeln des Servers konnten nicht wiederhergestellt werden. Die gesicherten Regeln stehen in {snapshotPath}.
            Stelle sie mit "restore-firewall --snapshot {snapshotPath} --azure-sql-server <Ressourcen-ID>" wieder her.
            """;
        await console.WriteLineAsync(warning);
        try
        {
            await File.AppendAllTextAsync(reportPath, Environment.NewLine + warning + Environment.NewLine);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            await console.WriteLineAsync($"Der Bericht {reportPath} konnte nicht ergänzt werden: {exception.Message}");
        }

        return false;
    }

    private static bool IsRefused(Exception exception) =>
        exception is UnauthorizedAccessException or RequestFailedException { Status: 403 };
}

/// <summary>The account may not list or write the firewall rules (FR-020a); the message names the missing permission.</summary>
public sealed class FirewallPermissionException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="message">The German message.</param>
    public FirewallPermissionException(string message)
        : base(message)
    {
    }
}
