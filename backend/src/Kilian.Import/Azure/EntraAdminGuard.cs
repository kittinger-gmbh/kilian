using System.Text.Json;
using Azure;
using Kilian.Import.Cli;

namespace Kilian.Import.Azure;

/// <summary>The Entra administrator saved before the run. JSON shape: <c>{ "savedAt": …, "previous": { "login", "sid", "tenantId" } | null }</c>.</summary>
/// <param name="SavedAt">When the snapshot was taken.</param>
/// <param name="Previous">The administrator before the run; null when the server had none.</param>
public sealed record EntraAdminSnapshot(DateTimeOffset SavedAt, EntraAdmin? Previous);

/// <summary>
/// Makes the signed-in user the Entra administrator of an Azure SQL target during a run and puts the previous administrator back
/// afterwards: saves the current administrator to a snapshot file before any change, sets the user, runs the import and restores the
/// snapshot in a finally (after success, failure, blocking findings and cancellation). Runs inside the firewall rule, so the restore
/// happens before the rule is removed.
/// </summary>
public static class EntraAdminGuard
{
    private const string PermissionMessage =
        "Der Entra-Administrator des Servers darf nicht gelesen oder geändert werden: fehlende Berechtigung Microsoft.Sql/servers/administrators/write";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>
    /// Runs <paramref name="run"/> with <paramref name="user"/> as the Entra administrator. When the user already is the administrator,
    /// nothing is changed or restored. A refused permission returns exit code 2 without running <paramref name="run"/>. A failed
    /// restore returns exit code 4, which wins over every other code; then the console and <paramref name="reportPath"/> (appended) name
    /// the snapshot file and the <c>restore-admin</c> command. After a successful restore the snapshot file is deleted.
    /// </summary>
    /// <param name="store">The administrator of the server.</param>
    /// <param name="snapshotPath">The snapshot file, next to the report.</param>
    /// <param name="reportPath">The report written by the run; a section is appended after a failed restore.</param>
    /// <param name="user">The signed-in user to make administrator.</param>
    /// <param name="now">The start of the run (stored in the snapshot).</param>
    /// <param name="run">The import, including the wait until the change took effect; returns its exit code.</param>
    /// <param name="console">Receives one line per step.</param>
    /// <param name="cancellationToken">Cancels the run; the restore still runs.</param>
    public static async Task<int> RunGuardedAsync(
        IEntraAdminStore store,
        string snapshotPath,
        string reportPath,
        EntraAdmin user,
        DateTimeOffset now,
        Func<CancellationToken, Task<int>> run,
        TextWriter console,
        CancellationToken cancellationToken)
    {
        EntraAdmin? previous;
        try
        {
            previous = await store.GetAsync(cancellationToken);
        }
        catch (Exception exception) when (IsRefused(exception))
        {
            await console.WriteLineAsync(PermissionMessage);
            return ExitCodes.Precondition;
        }

        if (previous is not null && previous.Sid == user.Sid)
        {
            await console.WriteLineAsync($"Entra-Administrator: {user.Login} ist bereits Administrator des Servers, keine Änderung nötig");
            return await run(cancellationToken);
        }

        await File.WriteAllTextAsync(snapshotPath, JsonSerializer.Serialize(new EntraAdminSnapshot(now, previous), Json), cancellationToken);
        await console.WriteLineAsync(
            $"Entra-Administrator: bisheriger Administrator {previous?.Login ?? "keiner"} gesichert in {snapshotPath}");

        var exitCode = ExitCodes.Failure;
        var refused = false;
        try
        {
            var set = false;
            try
            {
                await store.SetAsync(user, cancellationToken);
                set = true;
            }
            catch (Exception exception) when (IsRefused(exception))
            {
                await console.WriteLineAsync(PermissionMessage);
                exitCode = ExitCodes.Precondition;
                refused = true;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The change may be half applied after the snapshot was written: the restore below puts the old state back.
                await console.WriteLineAsync($"Der Entra-Administrator konnte nicht gesetzt werden: {exception.Message}");
            }

            if (set)
            {
                await console.WriteLineAsync($"Entra-Administrator: {user.Login} als Administrator des Servers gesetzt");
                exitCode = await run(cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            exitCode = ExitCodes.Cancelled;
        }
        finally
        {
            if (refused)
            {
                // Nothing was changed, so there is nothing to restore.
                File.Delete(snapshotPath);
            }
            else if (!await TryRestoreAsync(store, snapshotPath, reportPath, console))
            {
                exitCode = ExitCodes.FirewallRestoreFailed;
            }
        }

        return exitCode;
    }

    /// <summary>
    /// Makes the store equal to the snapshot: sets the previous administrator, or removes the administrator when there was none.
    /// Throws when a call fails.
    /// </summary>
    /// <param name="store">The administrator of the server.</param>
    /// <param name="snapshot">The state to restore.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public static async Task RestoreAsync(IEntraAdminStore store, EntraAdminSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (snapshot.Previous is null)
        {
            await store.DeleteAsync(cancellationToken);
        }
        else
        {
            await store.SetAsync(snapshot.Previous, cancellationToken);
        }
    }

    /// <summary>Restores the store from a snapshot file (<c>restore-admin --snapshot</c>). Returns the exit code of the command.</summary>
    /// <param name="store">The administrator of the server.</param>
    /// <param name="snapshotPath">The snapshot file written by an earlier run.</param>
    /// <param name="console">Receives the outcome.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public static async Task<int> RestoreFromFileAsync(IEntraAdminStore store, string snapshotPath, TextWriter console, CancellationToken cancellationToken)
    {
        EntraAdminSnapshot? snapshot = null;
        var hasPrevious = false;
        try
        {
            var text = await File.ReadAllTextAsync(snapshotPath, cancellationToken);
            using (var document = JsonDocument.Parse(text))
            {
                hasPrevious = document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("previous", out _);
            }

            snapshot = JsonSerializer.Deserialize<EntraAdminSnapshot>(text, Json);
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            await console.WriteLineAsync($"Die Snapshot-Datei {snapshotPath} ist nicht lesbar: {exception.Message}");
            return ExitCodes.Precondition;
        }

        // A file without the "previous" entry must never be read as "there was no administrator": that would delete the real one.
        if (snapshot is null || !hasPrevious)
        {
            await console.WriteLineAsync($"Die Snapshot-Datei {snapshotPath} enthält keinen Entra-Administrator-Stand.");
            return ExitCodes.Precondition;
        }

        try
        {
            await RestoreAsync(store, snapshot, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await console.WriteLineAsync($"Der Entra-Administrator konnte nicht wiederhergestellt werden: {exception.Message}");
            return ExitCodes.FirewallRestoreFailed;
        }

        await console.WriteLineAsync(snapshot.Previous is null
            ? "Entra-Administrator: der Server hatte vor dem Lauf keinen, der Administrator wurde entfernt"
            : $"Entra-Administrator: bisheriger Administrator {snapshot.Previous.Login} wiederhergestellt");
        return ExitCodes.Ok;
    }

    private static async Task<bool> TryRestoreAsync(IEntraAdminStore store, string snapshotPath, string reportPath, TextWriter console)
    {
        var restoreExit = await RestoreFromFileAsync(store, snapshotPath, console, CancellationToken.None);
        if (restoreExit == ExitCodes.Ok)
        {
            try
            {
                File.Delete(snapshotPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                await console.WriteLineAsync($"Die Snapshot-Datei {snapshotPath} konnte nicht gelöscht werden: {exception.Message}");
            }

            return true;
        }

        var warning = $"""
            ACHTUNG: Der Entra-Administrator des Servers konnte nicht wiederhergestellt werden. Der gesicherte Stand steht in {snapshotPath}.
            Stelle ihn mit "restore-admin --snapshot {snapshotPath} --azure-sql-server <Ressourcen-ID>" wieder her.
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
