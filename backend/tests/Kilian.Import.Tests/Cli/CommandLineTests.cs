using Kilian.Import.Cli;

namespace Kilian.Import.Tests.Cli;

/// <summary>Parsing of the command line per contracts/cli.md. Connection strings never come through here.</summary>
public sealed class CommandLineTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 9, 14, 30, 0, TimeSpan.FromHours(1));

    [Fact]
    public void TrialWithoutBackupIsRefused()
    {
        var result = CommandLine.Parse(["trial"], Now);

        Assert.Null(result.Options);
        Assert.Equal(ExitCodes.Precondition, result.ExitCode);
        Assert.Contains("--backup", result.Error);
    }

    [Fact]
    public void ImportWithoutBackupIsRefused()
    {
        var result = CommandLine.Parse(["import"], Now);

        Assert.Null(result.Options);
        Assert.Equal(ExitCodes.Precondition, result.ExitCode);
        Assert.Contains("--backup", result.Error);
    }

    [Fact]
    public void ReportDefaultsToTimestampedFileInBackupFolder()
    {
        var result = CommandLine.Parse(["trial", "--backup", "/import/KILIAN.bak"], Now);

        Assert.Null(result.Error);
        Assert.Equal(CommandKind.Trial, result.Options!.Command);
        Assert.Equal("/import/KILIAN.bak", result.Options.Backup);
        Assert.Equal("/import/kilian-import-20261109-143000.txt", result.Options.Report);
    }

    [Fact]
    public void ExplicitReportIsUsed()
    {
        var result = CommandLine.Parse(["import", "--backup", "/import/KILIAN.bak", "--report", "/import/bericht.txt"], Now);

        Assert.Null(result.Error);
        Assert.Equal(CommandKind.Import, result.Options!.Command);
        Assert.Equal("/import/bericht.txt", result.Options.Report);
    }

    [Fact]
    public void OptionsAcceptEqualsSyntax()
    {
        var result = CommandLine.Parse(["trial", "--backup=/import/KILIAN.bak", "--client-ip=10.0.0.7"], Now);

        Assert.Null(result.Error);
        Assert.Equal("/import/KILIAN.bak", result.Options!.Backup);
        Assert.Equal("10.0.0.7", result.Options.ClientIp);
    }

    [Fact]
    public void VendorFactorAcceptsCommaDecimal()
    {
        var result = CommandLine.Parse(["trial", "--backup", "/import/KILIAN.bak", "--vendor-factor", "Schaut=2,5"], Now);

        Assert.Null(result.Error);
        var answer = Assert.Single(result.Options!.VendorFactors);
        Assert.Equal("Schaut", answer.Name);
        Assert.Equal(2.5m, answer.Factor);
    }

    [Fact]
    public void VendorFactorAcceptsPointDecimal()
    {
        var result = CommandLine.Parse(["trial", "--backup", "/import/KILIAN.bak", "--vendor-factor", "Schaut=2.5"], Now);

        Assert.Null(result.Error);
        Assert.Equal(2.5m, Assert.Single(result.Options!.VendorFactors).Factor);
    }

    [Fact]
    public void VendorFactorIsRepeatableWithDistinctNames()
    {
        var result = CommandLine.Parse(
            ["import", "--backup", "/import/KILIAN.bak", "--vendor-factor", "Schaut=2,5", "--vendor-factor", "Nordic=3,0"],
            Now);

        Assert.Null(result.Error);
        Assert.Equal(2, result.Options!.VendorFactors.Count);
        Assert.Equal("Nordic", result.Options.VendorFactors[1].Name);
    }

    [Fact]
    public void VendorFactorNameDuplicateIgnoringCaseIsRefused()
    {
        var result = CommandLine.Parse(
            ["import", "--backup", "/import/KILIAN.bak", "--vendor-factor", "Schaut=2,5", "--vendor-factor", "schaut=3,0"],
            Now);

        Assert.Null(result.Options);
        Assert.Equal(ExitCodes.Precondition, result.ExitCode);
        Assert.Contains("Schaut", result.Error);
    }

    [Fact]
    public void VendorFactorWithoutNumberIsRefused()
    {
        var result = CommandLine.Parse(["trial", "--backup", "/import/KILIAN.bak", "--vendor-factor", "Schaut=viel"], Now);

        Assert.Null(result.Options);
        Assert.Equal(ExitCodes.Precondition, result.ExitCode);
    }

    [Fact]
    public void RestoreFirewallRequiresSnapshotAndServer()
    {
        var missingSnapshot = CommandLine.Parse(
            ["restore-firewall", "--azure-sql-server", "/subscriptions/s/resourceGroups/r/providers/Microsoft.Sql/servers/kilian"],
            Now);
        var missingServer = CommandLine.Parse(["restore-firewall", "--snapshot", "/import/KILIAN.firewall.json"], Now);

        Assert.Null(missingSnapshot.Options);
        Assert.Contains("--snapshot", missingSnapshot.Error);
        Assert.Null(missingServer.Options);
        Assert.Contains("--azure-sql-server", missingServer.Error);
    }

    [Fact]
    public void RestoreFirewallWithBothOptionsParses()
    {
        var result = CommandLine.Parse(
            [
                "restore-firewall",
                "--snapshot", "/import/KILIAN.firewall.json",
                "--azure-sql-server", "/subscriptions/s/resourceGroups/r/providers/Microsoft.Sql/servers/kilian",
            ],
            Now);

        Assert.Null(result.Error);
        Assert.Equal(CommandKind.RestoreFirewall, result.Options!.Command);
        Assert.Equal("/import/KILIAN.firewall.json", result.Options.Snapshot);
    }

    [Fact]
    public void RestoreAdminRequiresSnapshotAndServer()
    {
        var missingSnapshot = CommandLine.Parse(
            ["restore-admin", "--azure-sql-server", "/subscriptions/s/resourceGroups/r/providers/Microsoft.Sql/servers/kilian"],
            Now);
        var missingServer = CommandLine.Parse(["restore-admin", "--snapshot", "/import/KILIAN.admin.json"], Now);

        Assert.Null(missingSnapshot.Options);
        Assert.Contains("--snapshot", missingSnapshot.Error);
        Assert.Contains("restore-admin", missingSnapshot.Error);
        Assert.Null(missingServer.Options);
        Assert.Contains("--azure-sql-server", missingServer.Error);
    }

    [Fact]
    public void RestoreAdminWithBothOptionsParses()
    {
        var result = CommandLine.Parse(
            [
                "restore-admin",
                "--snapshot", "/import/KILIAN.admin.json",
                "--azure-sql-server", "/subscriptions/s/resourceGroups/r/providers/Microsoft.Sql/servers/kilian",
            ],
            Now);

        Assert.Null(result.Error);
        Assert.Equal(CommandKind.RestoreAdmin, result.Options!.Command);
        Assert.Equal("/import/KILIAN.admin.json", result.Options.Snapshot);
        Assert.StartsWith("/subscriptions/", result.Options.AzureSqlServer, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("trial")]
    [InlineData("import")]
    public void ClearTestDataIsAFlagWithoutValue(string command)
    {
        var withFlag = CommandLine.Parse([command, "--backup", "/import/KILIAN.bak", "--clear-test-data"], Now);
        var flagFirst = CommandLine.Parse([command, "--clear-test-data", "--backup", "/import/KILIAN.bak"], Now);
        var withoutFlag = CommandLine.Parse([command, "--backup", "/import/KILIAN.bak"], Now);

        Assert.Null(withFlag.Error);
        Assert.True(withFlag.Options!.ClearTestData);
        Assert.Equal("/import/KILIAN.bak", withFlag.Options.Backup);
        Assert.True(flagFirst.Options!.ClearTestData);
        Assert.False(withoutFlag.Options!.ClearTestData);
    }

    [Theory]
    [InlineData("trial")]
    [InlineData("import")]
    public void SkipBlockedArticlesIsAFlagWithoutValue(string command)
    {
        var withFlag = CommandLine.Parse([command, "--backup", "/import/KILIAN.bak", "--skip-blocked-articles"], Now);
        var withoutFlag = CommandLine.Parse([command, "--backup", "/import/KILIAN.bak"], Now);
        var withValue = CommandLine.Parse([command, "--backup", "/import/KILIAN.bak", "--skip-blocked-articles=ja"], Now);

        Assert.True(withFlag.Options!.SkipBlockedArticles);
        Assert.False(withoutFlag.Options!.SkipBlockedArticles);
        Assert.Null(withValue.Options);
        Assert.Contains("--skip-blocked-articles", withValue.Error);
    }

    [Fact]
    public void SkipBlockedArticlesIsRefusedForTheRestoreCommands()
    {
        var result = CommandLine.Parse(
            [
                "restore-admin",
                "--snapshot", "/import/x.json",
                "--azure-sql-server", "/subscriptions/s/resourceGroups/r/providers/Microsoft.Sql/servers/kilian",
                "--skip-blocked-articles",
            ],
            Now);

        Assert.Null(result.Options);
        Assert.Contains("gilt nicht für den Befehl", result.Error);
    }

    [Fact]
    public void ClearTestDataWithAValueIsRefused()
    {
        var result = CommandLine.Parse(["trial", "--backup", "/import/KILIAN.bak", "--clear-test-data=ja"], Now);

        Assert.Null(result.Options);
        Assert.Equal(ExitCodes.Precondition, result.ExitCode);
        Assert.Contains("--clear-test-data", result.Error);
    }

    [Theory]
    [InlineData("restore-firewall")]
    [InlineData("restore-admin")]
    public void ClearTestDataIsRefusedForTheRestoreCommands(string command)
    {
        var result = CommandLine.Parse(
            [
                command,
                "--snapshot", "/import/x.json",
                "--azure-sql-server", "/subscriptions/s/resourceGroups/r/providers/Microsoft.Sql/servers/kilian",
                "--clear-test-data",
            ],
            Now);

        Assert.Null(result.Options);
        Assert.Equal(ExitCodes.Precondition, result.ExitCode);
        Assert.Contains("gilt nicht für den Befehl", result.Error);
    }

    [Fact]
    public void OptionOfAnotherCommandIsRefused()
    {
        var result = CommandLine.Parse(["trial", "--backup", "/import/KILIAN.bak", "--snapshot", "/import/x.json"], Now);

        Assert.Null(result.Options);
        Assert.Equal(ExitCodes.Precondition, result.ExitCode);
    }

    [Fact]
    public void UnknownOptionIsRefusedInGerman()
    {
        var result = CommandLine.Parse(["trial", "--backup", "/import/KILIAN.bak", "--turbo"], Now);

        Assert.Null(result.Options);
        Assert.Equal(ExitCodes.Precondition, result.ExitCode);
        Assert.Contains("Unbekannte Option", result.Error);
        Assert.Contains("--turbo", result.Error);
    }

    [Fact]
    public void OptionWithoutValueIsRefused()
    {
        var result = CommandLine.Parse(["trial", "--backup"], Now);

        Assert.Null(result.Options);
        Assert.Equal(ExitCodes.Precondition, result.ExitCode);
    }

    [Fact]
    public void InvalidClientIpIsRefused()
    {
        var result = CommandLine.Parse(["trial", "--backup", "/import/KILIAN.bak", "--client-ip", "kein-ip"], Now);

        Assert.Null(result.Options);
        Assert.Equal(ExitCodes.Precondition, result.ExitCode);
    }

    [Fact]
    public void ConnectionStringArgumentIsRefusedWithoutEchoingIt()
    {
        var result = CommandLine.Parse(
            ["trial", "--backup", "/import/KILIAN.bak", "Server=tcp:kilian.database.windows.net;Database=kilian;Password=GeheimesWort1!"],
            Now);

        Assert.Null(result.Options);
        Assert.Equal(ExitCodes.Precondition, result.ExitCode);
        Assert.DoesNotContain("GeheimesWort1", result.Error);
        Assert.DoesNotContain("kilian.database.windows.net", result.Error);
    }

    [Fact]
    public void ConnectionStringInOptionValueIsRefused()
    {
        var result = CommandLine.Parse(
            ["trial", "--backup", "Server=tcp:x;Password=GeheimesWort1!"],
            Now);

        Assert.Null(result.Options);
        Assert.DoesNotContain("GeheimesWort1", result.Error);
    }

    [Fact]
    public void MissingCommandIsRefused()
    {
        var result = CommandLine.Parse([], Now);

        Assert.Null(result.Options);
        Assert.Equal(ExitCodes.Precondition, result.ExitCode);
    }

    [Fact]
    public void UnknownCommandIsRefused()
    {
        var result = CommandLine.Parse(["probelauf", "--backup", "/import/KILIAN.bak"], Now);

        Assert.Null(result.Options);
        Assert.Equal(ExitCodes.Precondition, result.ExitCode);
    }

    [Fact]
    public void HelpIsAcceptedWithoutOtherOptions()
    {
        var result = CommandLine.Parse(["--help"], Now);

        Assert.Null(result.Error);
        Assert.Equal(CommandKind.Help, result.Options!.Command);
    }
}
