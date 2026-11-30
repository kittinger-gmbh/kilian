using Kilian.Import.Azure;
using Kilian.Import.Checks;
using Kilian.Import.Cli;
using Kilian.Import.Legacy;
using Kilian.Import.Report;
using Microsoft.Data.SqlClient;

namespace Kilian.Import;

/// <summary>
/// Entry point of the legacy data import command line tool (feature 009).
/// </summary>
public static class Program
{
    private const string TargetVariable = "KILIAN_IMPORT_TARGET";

    private const string Usage = """
        Verwendung: kilian-import <Befehl> [Optionen]

        Befehle:
          trial --backup <Datei> [--report <Datei>] [--vendor-factor "Name=Faktor"]... [--clear-test-data] [--skip-blocked-articles]
                [--azure-sql-server <Ressourcen-ID> [--client-ip <IP>]]
                                                Vollständiger Lauf, danach Rollback. Ändert nichts im Ziel.
          import (dieselben Optionen)           Vollständiger Lauf, Commit bei Erfolg.
          restore-firewall --snapshot <Datei> --azure-sql-server <Ressourcen-ID>
                                                Stellt die Firewall-Regeln aus einer Snapshot-Datei wieder her.
          restore-admin --snapshot <Datei> --azure-sql-server <Ressourcen-ID>
                                                Stellt den Entra-Administrator des Servers aus einer Snapshot-Datei wieder her.

        Optionen:
          --clear-test-data                     Löscht vor dem Schreiben ALLE vorhandenen Daten im Ziel (Artikel, Lieferanten,
                                                Bewegungen, Inventuren usw.; nicht die Migrationshistorie und die festen
                                                Bewegungsgründe) in derselben Transaktion. Ersetzt die Prüfung "Ziel ist leer".
                                                Im Probelauf wird das Löschen zurückgerollt. Das Konto braucht DELETE-Rechte.
          --skip-blocked-articles               Lässt Artikel mit blockierenden Befunden weg (samt ihren Lagerbewegungen) und übernimmt
                                                den Rest. Die weggelassenen Artikel stehen im Bericht unter "Übersprungen".
                                                Blockierende Befunde zu Lieferanten, Kategorien oder Bewegungen halten den Lauf weiter an.
          --azure-sql-server                    Meldet sich an Azure an, öffnet die Firewall für die eigene IP und macht das
                                                angemeldete Konto für die Dauer des Laufs zum Entra-Administrator des Servers.
                                                Beides wird danach zurückgesetzt.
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

            if (options.Command == CommandKind.RestoreAdmin)
            {
                return await AzureImport.RestoreAdminAsync(options, Console.Out, cancellation.Token);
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
                    new ImportRunOptions(mode, options.Backup!, options.Report!, options.VendorFactors, options.ClearTestData, options.SkipBlockedArticles),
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
