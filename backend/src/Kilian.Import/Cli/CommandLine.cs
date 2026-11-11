using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Kilian.Import.Cli;

/// <summary>The commands of the tool.</summary>
public enum CommandKind
{
    /// <summary><c>--help</c> or <c>-h</c>.</summary>
    Help,

    /// <summary>Full run, then rollback.</summary>
    Trial,

    /// <summary>Full run, commit on success.</summary>
    Import,

    /// <summary>Restores the Azure SQL firewall rules from a snapshot file.</summary>
    RestoreFirewall,

    /// <summary>Restores the Entra administrator of the Azure SQL server from a snapshot file.</summary>
    RestoreAdmin,
}

/// <summary>A pre-given answer for a vendor merge with differing factors (<c>--vendor-factor "Name=Faktor"</c>).</summary>
/// <param name="Name">Vendor name as written in the old system; compared ignoring case.</param>
/// <param name="Factor">The calculation factor to use for the merged vendor.</param>
public sealed record VendorFactorAnswer(string Name, decimal Factor);

/// <summary>The parsed command line. Options that do not apply to the command are null or empty.</summary>
/// <param name="Command">The command.</param>
/// <param name="Backup">Path of the <c>.bak</c> inside the container (<c>trial</c>, <c>import</c>).</param>
/// <param name="Report">Report path (<c>trial</c>, <c>import</c>); the default lies next to the backup.</param>
/// <param name="AzureSqlServer">ARM id of the target Azure SQL server, if any.</param>
/// <param name="ClientIp">IP for the temporary firewall rule, if given.</param>
/// <param name="VendorFactors">Pre-given vendor factor answers, in the order given.</param>
/// <param name="Snapshot">Snapshot file (<c>restore-firewall</c>, <c>restore-admin</c>).</param>
/// <param name="ClearTestData"><c>--clear-test-data</c> (<c>trial</c>, <c>import</c>): delete all existing data in the target instead of requiring it to be empty.</param>
/// <param name="SkipBlockedArticles"><c>--skip-blocked-articles</c> (<c>trial</c>, <c>import</c>): leave out articles with blocking findings instead of stopping the run.</param>
public sealed record CommandLineOptions(
    CommandKind Command,
    string? Backup = null,
    string? Report = null,
    string? AzureSqlServer = null,
    string? ClientIp = null,
    IReadOnlyList<VendorFactorAnswer>? VendorFactors = null,
    string? Snapshot = null,
    bool ClearTestData = false,
    bool SkipBlockedArticles = false)
{
    /// <summary>The vendor factor answers; never null.</summary>
    public IReadOnlyList<VendorFactorAnswer> VendorFactors { get; init; } = VendorFactors ?? [];
}

/// <summary>The outcome of parsing: either options or a German usage error.</summary>
/// <param name="Options">The parsed options; null when <see cref="Error"/> is set.</param>
/// <param name="Error">The usage error in German; never echoes a connection string or secret.</param>
public sealed record CommandLineResult(CommandLineOptions? Options, string? Error)
{
    /// <summary>0 when parsed, <see cref="ExitCodes.Precondition"/> for a usage error (exit code 2).</summary>
    public int ExitCode => Error is null ? ExitCodes.Ok : ExitCodes.Precondition;
}

/// <summary>
/// Parses the arguments of <c>kilian-import</c> (contracts/cli.md). Connection strings are refused as arguments: they are read from
/// <c>KILIAN_IMPORT_TARGET</c> only (FR-007).
/// </summary>
public static partial class CommandLine
{
    private const string TargetVariable = "KILIAN_IMPORT_TARGET";

    private static readonly IReadOnlyDictionary<CommandKind, string[]> AllowedOptions = new Dictionary<CommandKind, string[]>
    {
        [CommandKind.Help] = [],
        [CommandKind.Trial] = ["--backup", "--report", "--azure-sql-server", "--client-ip", "--vendor-factor", "--clear-test-data", "--skip-blocked-articles"],
        [CommandKind.Import] = ["--backup", "--report", "--azure-sql-server", "--client-ip", "--vendor-factor", "--clear-test-data", "--skip-blocked-articles"],
        [CommandKind.RestoreFirewall] = ["--snapshot", "--azure-sql-server"],
        [CommandKind.RestoreAdmin] = ["--snapshot", "--azure-sql-server"],
    };

    /// <summary>
    /// Parses <paramref name="args"/>. <paramref name="now"/> provides the timestamp of the default report name.
    /// </summary>
    /// <param name="args">The arguments as given to the program.</param>
    /// <param name="now">The start time of the run.</param>
    /// <returns>The options, or the usage error.</returns>
    public static CommandLineResult Parse(IReadOnlyList<string> args, DateTimeOffset now)
    {
        if (args.Any(LooksLikeConnectionString))
        {
            return Refuse($"Verbindungszeichenfolgen werden nicht als Argument übergeben. Das Ziel gehört in die Umgebungsvariable {TargetVariable}.");
        }

        if (args.Count == 0)
        {
            return Refuse("Befehl fehlt. Erlaubt sind: trial, import, restore-firewall, restore-admin.");
        }

        if (args[0] is "--help" or "-h")
        {
            return new CommandLineResult(new CommandLineOptions(CommandKind.Help), null);
        }

        var command = args[0] switch
        {
            "trial" => CommandKind.Trial,
            "import" => CommandKind.Import,
            "restore-firewall" => CommandKind.RestoreFirewall,
            "restore-admin" => CommandKind.RestoreAdmin,
            _ => (CommandKind?)null,
        };
        if (command is null)
        {
            return Refuse($"Unbekannter Befehl \"{args[0]}\". Erlaubt sind: trial, import, restore-firewall, restore-admin.");
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var vendorFactors = new List<VendorFactorAnswer>();
        var clearTestData = false;
        var skipBlockedArticles = false;
        var allowed = AllowedOptions[command.Value];

        for (var index = 1; index < args.Count; index++)
        {
            var argument = args[index];
            if (!argument.StartsWith("--", StringComparison.Ordinal))
            {
                return Refuse($"Unerwartetes Argument \"{argument}\".");
            }

            var equals = argument.IndexOf('=', StringComparison.Ordinal);
            var name = equals >= 0 ? argument[..equals] : argument;
            if (!allowed.Contains(name, StringComparer.Ordinal))
            {
                return Refuse(IsKnownOption(name)
                    ? $"Option {name} gilt nicht für den Befehl {args[0]}."
                    : $"Unbekannte Option \"{name}\".");
            }

            if (name == "--clear-test-data")
            {
                if (equals >= 0)
                {
                    return Refuse("Option --clear-test-data braucht keinen Wert.");
                }

                clearTestData = true;
                continue;
            }

            if (name == "--skip-blocked-articles")
            {
                if (equals >= 0)
                {
                    return Refuse("Option --skip-blocked-articles braucht keinen Wert.");
                }

                skipBlockedArticles = true;
                continue;
            }

            string value;
            if (equals >= 0)
            {
                value = argument[(equals + 1)..];
            }
            else
            {
                if (index + 1 >= args.Count || args[index + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    return Refuse($"Option {name} braucht einen Wert.");
                }

                value = args[++index];
            }

            if (name == "--vendor-factor")
            {
                var (answer, error) = ParseVendorFactor(value);
                if (answer is null)
                {
                    return Refuse(error ?? "--vendor-factor ist ungültig.");
                }

                var duplicate = vendorFactors.FirstOrDefault(existing => string.Equals(existing.Name, answer.Name, StringComparison.OrdinalIgnoreCase));
                if (duplicate is not null)
                {
                    return Refuse($"Lieferant \"{duplicate.Name}\" ist mehrfach angegeben.");
                }

                vendorFactors.Add(answer);
                continue;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                return Refuse($"Option {name} braucht einen Wert.");
            }

            if (values.ContainsKey(name))
            {
                return Refuse($"Option {name} ist mehrfach angegeben.");
            }

            values[name] = value;
        }

        if (values.TryGetValue("--client-ip", out var clientIp) && !IPAddress.TryParse(clientIp, out _))
        {
            return Refuse("--client-ip erwartet eine IP-Adresse.");
        }

        if (values.TryGetValue("--azure-sql-server", out var azureSqlServer)
            && !ServerIdPattern().IsMatch(azureSqlServer))
        {
            return Refuse("--azure-sql-server erwartet die Resource-ID des Servers, ohne /databases/… (/subscriptions/…/providers/Microsoft.Sql/servers/<server>).");
        }

        return command.Value switch
        {
            CommandKind.Help => new CommandLineResult(new CommandLineOptions(CommandKind.Help), null),
            CommandKind.RestoreFirewall or CommandKind.RestoreAdmin => ParseRestore(command.Value, values),
            _ => ParseRun(command.Value, values, vendorFactors, clearTestData, skipBlockedArticles, now),
        };
    }

    private static CommandLineResult ParseRun(
        CommandKind command,
        Dictionary<string, string> values,
        List<VendorFactorAnswer> vendorFactors,
        bool clearTestData,
        bool skipBlockedArticles,
        DateTimeOffset now)
    {
        if (!values.TryGetValue("--backup", out var backup))
        {
            return Refuse($"--backup ist für {CommandName(command)} erforderlich.");
        }

        var report = values.TryGetValue("--report", out var explicitReport)
            ? explicitReport
            : Path.Combine(Path.GetDirectoryName(backup) ?? "", $"kilian-import-{now:yyyyMMdd-HHmmss}.txt");

        return new CommandLineResult(
            new CommandLineOptions(
                command,
                Backup: backup,
                Report: report,
                AzureSqlServer: values.GetValueOrDefault("--azure-sql-server"),
                ClientIp: values.GetValueOrDefault("--client-ip"),
                VendorFactors: vendorFactors,
                ClearTestData: clearTestData,
                SkipBlockedArticles: skipBlockedArticles),
            null);
    }

    private static CommandLineResult ParseRestore(CommandKind command, Dictionary<string, string> values)
    {
        if (!values.TryGetValue("--snapshot", out var snapshot))
        {
            return Refuse($"--snapshot ist für {CommandName(command)} erforderlich.");
        }

        if (!values.TryGetValue("--azure-sql-server", out var azureSqlServer))
        {
            return Refuse($"--azure-sql-server ist für {CommandName(command)} erforderlich.");
        }

        return new CommandLineResult(
            new CommandLineOptions(command, AzureSqlServer: azureSqlServer, Snapshot: snapshot),
            null);
    }

    private static (VendorFactorAnswer? Answer, string? Error) ParseVendorFactor(string value)
    {
        var equals = value.LastIndexOf('=');
        if (equals < 0)
        {
            return (null, "--vendor-factor erwartet \"Name=Faktor\", zum Beispiel \"Schaut=2,5\".");
        }

        var name = value[..equals].Trim();
        var factorText = value[(equals + 1)..].Trim().Replace(',', '.');
        if (name.Length == 0)
        {
            return (null, "--vendor-factor erwartet einen Lieferantennamen vor dem Gleichheitszeichen.");
        }

        if (!decimal.TryParse(factorText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var factor))
        {
            return (null, $"Der Faktor für \"{name}\" ist keine Zahl.");
        }

        return (new VendorFactorAnswer(name, factor), null);
    }

    private static bool IsKnownOption(string name) =>
        AllowedOptions.Values.Any(options => options.Contains(name, StringComparer.Ordinal)) || name == "--snapshot";

    private static string CommandName(CommandKind command) => command switch
    {
        CommandKind.Trial => "trial",
        CommandKind.Import => "import",
        CommandKind.RestoreFirewall => "restore-firewall",
        CommandKind.RestoreAdmin => "restore-admin",
        _ => "help",
    };

    private static bool LooksLikeConnectionString(string argument) =>
        argument.Contains(';', StringComparison.Ordinal) || ConnectionKeyword().IsMatch(argument);

    private static CommandLineResult Refuse(string message) => new(null, message);

    [GeneratedRegex(@"(?i)\b(server|data source|password|pwd|user id|initial catalog|database)\s*=")]
    private static partial Regex ConnectionKeyword();

    [GeneratedRegex(@"(?i)^/subscriptions/[^/]+/resourceGroups/[^/]+/providers/Microsoft\.Sql/servers/[^/]+/?$")]
    private static partial Regex ServerIdPattern();
}
