using Azure.Core;
using Kilian.Import.Cli;
using Microsoft.Data.SqlClient;

namespace Kilian.Import.Azure;

/// <summary>
/// The Azure part of a run (research R3): one sign-in, client IP, firewall guard around the import, and the <c>restore-firewall</c> command.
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

        var probe = await ProbeAsync(target, Configure, cancellationToken);
        if (probe is null)
        {
            await console.WriteLineAsync("Firewall: Zugriff besteht bereits, keine Regel nötig");
            return await run(Configure, cancellationToken);
        }

        if (probe.Number != FirewallBlockedError && options.ClientIp is null)
        {
            await console.WriteLineAsync("Das Ziel ist nicht erreichbar (Fehler " + probe.Number + "). Prüfe Server, Datenbank und Anmeldung.");
            return ExitCodes.Failure;
        }

        var address = ClientIp.Resolve(options.ClientIp, probe.Message);
        if (address is null)
        {
            await console.WriteLineAsync(ClientIp.MissingMessage);
            return ExitCodes.Precondition;
        }

        var store = new ArmFirewallRuleStore(credential, options.AzureSqlServer!);
        var report = options.Report!;
        return await FirewallGuard.RunGuardedAsync(
            store,
            report + ".firewall.json",
            report,
            address,
            DateTimeOffset.Now,
            async ct =>
            {
                await console.WriteLineAsync("Warte, bis die Firewall-Regel wirksam ist (bis zu 5 Minuten)…");
                var reachable = await WaitUntilAsync(
                    async token => await ProbeAsync(target, Configure, token) is null,
                    WaitAttempts,
                    WaitInterval,
                    ct);
                if (!reachable)
                {
                    await console.WriteLineAsync("Das Ziel ist auch nach dem Anlegen der Firewall-Regel nicht erreichbar.");
                    return ExitCodes.Precondition;
                }

                return await run(Configure, ct);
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

    /// <summary>Calls <paramref name="probe"/> until it succeeds, at most <paramref name="attempts"/> times, pausing between calls.</summary>
    /// <param name="probe">Returns true when the target is reachable.</param>
    /// <param name="attempts">The maximum number of calls.</param>
    /// <param name="interval">The pause between two calls.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public static async Task<bool> WaitUntilAsync(
        Func<CancellationToken, Task<bool>> probe,
        int attempts,
        TimeSpan interval,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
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
}
