using Kilian.Import.Azure;
using Kilian.Import.Checks;
using Kilian.Import.Cli;
using Kilian.Import.Legacy;
using Kilian.Import.Report;
using Microsoft.Data.SqlClient;

namespace Kilian.Import;

/// <summary>
/// Entry point of the legacy data import command line tool (feature 006).
/// </summary>
public static class Program
{
    private const string TargetVariable = "KILIAN_IMPORT_TARGET";

    private const string Usage = """
        Verwendung: kilian-import <Befehl> [Optionen]

        Befehle:
          trial                                 Vollständiger Lauf, danach Rollback. Ändert nichts im Ziel.
          import                                Vollständiger Lauf, Commit bei Erfolg.
          restore-firewall --snapshot <Datei> --azure-sql-server <Ressourcen-ID>
                                                Stellt die Firewall-Regeln aus einer Snapshot-Datei wieder her.
        """;

    /// <summary>
    /// Parses the arguments, runs <c>trial</c> or <c>import</c> against the target in <c>KILIAN_IMPORT_TARGET</c> and returns the
    /// exit code (contracts/cli.md). Ctrl+C cancels the run (exit code 5).
    /// </summary>
    /// <param name="args">Command line arguments.</param>
    /// <returns>The exit code.</returns>
    public static async Task<int> Main(string[] args)
    {
        var parsed = CommandLine.Parse(args, DateTimeOffset.Now);
        if (parsed.Error is not null)
        {
            Console.Error.WriteLine(parsed.Error);
            return parsed.ExitCode;
        }

        var options = parsed.Options!;
        if (options.Command == CommandKind.Help)
        {
            Console.WriteLine(Usage);
            return ExitCodes.Ok;
        }

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler onCancel = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };

        Console.CancelKeyPress += onCancel;
        EmbeddedSqlServer? embedded = null;
        try
        {
            if (options.Command == CommandKind.RestoreFirewall)
            {
                return await AzureImport.RestoreFirewallAsync(options, Console.Out, cancellation.Token);
            }

            var target = Environment.GetEnvironmentVariable(TargetVariable);
            if (string.IsNullOrWhiteSpace(target))
            {
                Console.Error.WriteLine($"Das Ziel fehlt. Setze die Umgebungsvariable {TargetVariable} auf die Verbindungszeichenfolge der kilian-Datenbank.");
                return ExitCodes.Precondition;
            }

            var mode = options.Command == CommandKind.Import ? ImportMode.Import : ImportMode.Trial;
            async Task<int> Execute(Action<SqlConnection>? configure, CancellationToken ct)
            {
                var setup = new ImportRunSetup(
                    new ImportRunOptions(mode, options.Backup!, options.Report!, options.VendorFactors),
                    async token =>
                    {
                        embedded = await EmbeddedSqlServer.StartAsync(token);
                        return embedded.ConnectionString;
                    },
                    target,
                    Console.Out)
                {
                    VendorFactorAsker = new ConsoleVendorFactorAsker(),
                    ConfigureTargetConnection = configure,
                };

                return (await ImportRun.ExecuteAsync(setup, ct)).ExitCode;
            }

            return options.AzureSqlServer is null
                ? await Execute(null, cancellation.Token)
                : await AzureImport.RunAsync(options, target, Execute, Console.Out, cancellation.Token);
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
            if (embedded is not null)
            {
                await embedded.DisposeAsync();
            }
        }
    }
}
