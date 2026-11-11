using Azure.Core;
using Kilian.Import.Cli;
using Microsoft.Data.SqlClient;

namespace Kilian.Import.Azure;

/// <summary>
/// The Azure part of a run (research R3): one sign-in, client IP, firewall guard and Entra administrator guard around the import, and the
/// <c>restore-firewall</c> and <c>restore-admin</c> commands.
/// Only used with <c>--azure-sql-server</c>; local runs do not touch it.
/// </summary>
public static class AzureImport
{
    /// <summary>The SQL error number "Client with IP address … is not allowed to access the server".</summary>
    public const int FirewallBlockedError = 40615;

    /// <summary>How often the target is probed after the rule was added (a new rule needs a while to take effect).</summary>
    public const int WaitAttempts = 20;

    /// <summary>The pause between two probes.</summary>
    public static readonly TimeSpan WaitInterval = TimeSpan.FromSeconds(15);

    /// <summary>How often the target is probed after the Entra administrator was changed (the change needs a while to take effect).</summary>
    public const int AdminWaitAttempts = 40;

    /// <summary>
    /// Signs in, guards the firewall and runs <paramref name="run"/> with the token-based connection configuration. Returns the exit code.
    /// </summary>
    /// <param name="options">The parsed options (<c>--azure-sql-server</c> is set).</param>
    /// <param name="target">The target connection string from the environment.</param>
    /// <param name="run">The import; receives the connection configuration and returns its exit code.</param>
    /// <param name="console">Receives progress and errors.</param>
    /// <param name="cancellationToken">Cancels the run; the firewall is still restored.</param>
    public static async Task<int> RunAsync(
        CommandLineOptions options,
        string target,
        Func<Action<SqlConnection>, CancellationToken, Task<int>> run,
        TextWriter console,
        CancellationToken cancellationToken)
    {
        var refusal = AzureSignIn.CredentialRefusal(target);
        if (refusal is not null)
        {
            await console.WriteLineAsync(refusal);
            return ExitCodes.Precondition;
        }

        var credential = AzureSignIn.CreateCredential(console);
        void Configure(SqlConnection connection) => AzureSignIn.ConfigureSql(connection, credential);

        // Sign in before the first connection: inside OpenAsync the device code would have to be entered within the connect timeout.
        // The credential caches the token, so the connections below get it at once.
        await AzureSignIn.GetSignedInUserAsync(credential, cancellationToken);

        var report = options.Report!;

        // The signed-in user becomes the Entra administrator for the run (inside the firewall rule, so the administrator is restored
        // before the rule is removed); an administrator that already is the user is left alone.
        Task<int> RunAsAdmin(CancellationToken ct) => RunAsEntraAdminAsync(options, credential, target, Configure, run, console, ct);

        var probe = await ProbeAsync(target, Configure, cancellationToken);
        if (probe is null)
        {
            await console.WriteLineAsync("Firewall: Zugriff besteht bereits, keine Regel nötig");
            return await RunAsAdmin(cancellationToken);
        }

        if (probe.Number != FirewallBlockedError && options.ClientIp is null)
        {
            await console.WriteLineAsync("Das Ziel ist nicht erreichbar (Fehler " + probe.Number + ": " + probe.Message + "). Prüfe Server, Datenbank und Anmeldung.");
            return ExitCodes.Failure;
        }

        var address = ClientIp.Resolve(options.ClientIp, probe.Message);
        if (address is null)
        {
            await console.WriteLineAsync(ClientIp.MissingMessage);
            return ExitCodes.Precondition;
        }

        var store = new ArmFirewallRuleStore(credential, options.AzureSqlServer!);
        return await FirewallGuard.RunGuardedAsync(
            store,
            report + ".firewall.json",
            report,
            address,
            DateTimeOffset.Now,
            async ct =>
            {
                await console.WriteLineAsync("Warte, bis die Firewall-Regel wirksam ist (bis zu 5 Minuten)…");
                SqlException? last = null;
                var reachable = await WaitUntilAsync(
                    async token =>
                    {
                        // Any answer other than the firewall refusal (40615) or a connection that does not come up (number 0) means the
                        // rule works: a login failure is expected here, because the signed-in user becomes administrator only afterwards.
                        last = await ProbeAsync(target, Configure, token);
                        return last is null || (last.Number != FirewallBlockedError && last.Number != 0);
                    },
                    WaitAttempts,
                    WaitInterval,
                    ct,
                    (attempt, max) => console.WriteLine($"      Versuch {attempt} von {max} …"));
                if (!reachable)
                {
                    await console.WriteLineAsync(
                        "Das Ziel ist auch nach dem Anlegen der Firewall-Regel nicht erreichbar (Fehler " + last?.Number + ": " + last?.Message + ").");
                    return ExitCodes.Precondition;
                }

                return await RunAsAdmin(ct);
            },
            console,
            cancellationToken);
    }

    private static async Task<int> RunAsEntraAdminAsync(
        CommandLineOptions options,
        TokenCredential credential,
        string target,
        Action<SqlConnection> configure,
        Func<Action<SqlConnection>, CancellationToken, Task<int>> run,
        TextWriter console,
        CancellationToken cancellationToken)
    {
        var user = await AzureSignIn.GetSignedInUserAsync(credential, cancellationToken);
        if (user is null)
        {
            await console.WriteLineAsync(
                "Das angemeldete Konto konnte aus dem Token nicht bestimmt werden (Objekt-ID, Mandant oder Benutzername fehlt). Melde dich mit einem Benutzerkonto an.");
            return ExitCodes.Precondition;
        }

        var report = options.Report!;
        var store = new ArmEntraAdminStore(credential, options.AzureSqlServer!);
        return await EntraAdminGuard.RunGuardedAsync(
            store,
            report + ".admin.json",
            report,
            user,
            DateTimeOffset.Now,
            async ct =>
            {
                await console.WriteLineAsync("Entra-Administrator: Warte, bis die Änderung wirksam ist (bis zu 10 Minuten)…");
                var effective = await WaitUntilAsync(
                    async token => await ProbeAdminAsync(target, configure, token),
                    AdminWaitAttempts,
                    WaitInterval,
                    ct,
                    (attempt, max) => console.WriteLine($"      Versuch {attempt} von {max} …"));
                if (!effective)
                {
                    await console.WriteLineAsync("Das Ziel ist auch nach dem Setzen des Entra-Administrators nicht mit voller Berechtigung erreichbar.");
                    return ExitCodes.Precondition;
                }

                return await run(configure, ct);
            },
            console,
            cancellationToken);
    }

    /// <summary>The <c>restore-firewall</c> command: signs in and restores the rules from the snapshot file.</summary>
    /// <param name="options">The parsed options (<c>--snapshot</c> and <c>--azure-sql-server</c>).</param>
    /// <param name="console">Receives the outcome.</param>
    /// <param name="cancellationToken">Cancels the command.</param>
    public static Task<int> RestoreFirewallAsync(CommandLineOptions options, TextWriter console, CancellationToken cancellationToken)
    {
        TokenCredential credential = AzureSignIn.CreateCredential(console);
        var store = new ArmFirewallRuleStore(credential, options.AzureSqlServer!);
        return FirewallGuard.RestoreFromFileAsync(store, options.Snapshot!, console, cancellationToken);
    }

    /// <summary>The <c>restore-admin</c> command: signs in and restores the Entra administrator from the snapshot file.</summary>
    /// <param name="options">The parsed options (<c>--snapshot</c> and <c>--azure-sql-server</c>).</param>
    /// <param name="console">Receives the outcome.</param>
    /// <param name="cancellationToken">Cancels the command.</param>
    public static Task<int> RestoreAdminAsync(CommandLineOptions options, TextWriter console, CancellationToken cancellationToken)
    {
        TokenCredential credential = AzureSignIn.CreateCredential(console);
        var store = new ArmEntraAdminStore(credential, options.AzureSqlServer!);
        return EntraAdminGuard.RestoreFromFileAsync(store, options.Snapshot!, console, cancellationToken);
    }

    /// <summary>Calls <paramref name="probe"/> until it succeeds, at most <paramref name="attempts"/> times, pausing between calls.</summary>
    /// <param name="probe">Returns true when the target is reachable.</param>
    /// <param name="attempts">The maximum number of calls.</param>
    /// <param name="interval">The pause between two calls.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <param name="onAttempt">Called before each call with the attempt number and the maximum, to show progress; null for none.</param>
    public static async Task<bool> WaitUntilAsync(
        Func<CancellationToken, Task<bool>> probe,
        int attempts,
        TimeSpan interval,
        CancellationToken cancellationToken,
        Action<int, int>? onAttempt = null)
    {
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            onAttempt?.Invoke(attempt, attempts);
            if (await probe(cancellationToken))
            {
                return true;
            }

            if (attempt < attempts)
            {
                await Task.Delay(interval, cancellationToken);
            }
        }

        return false;
    }

    private static async Task<SqlException?> ProbeAsync(
        string target,
        Action<SqlConnection> configure,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = new SqlConnection(target);
            configure(connection);
            await connection.OpenAsync(cancellationToken);
            return null;
        }
        catch (SqlException exception)
        {
            return exception;
        }
    }

    /// <summary>
    /// True when a fresh login to the target works and is a database owner (as an Entra administrator is). Pooled connections are dropped
    /// first so that the probe sees the permissions of a new login.
    /// </summary>
    private static async Task<bool> ProbeAdminAsync(string target, Action<SqlConnection> configure, CancellationToken cancellationToken)
    {
        try
        {
            SqlConnection.ClearAllPools();
            await using var connection = new SqlConnection(target);
            configure(connection);
            await connection.OpenAsync(cancellationToken);
            await using var command = new SqlCommand("SELECT IS_MEMBER(N'db_owner')", connection);
            return await command.ExecuteScalarAsync(cancellationToken) is int member && member == 1;
        }
        catch (SqlException)
        {
            return false;
        }
    }
}
