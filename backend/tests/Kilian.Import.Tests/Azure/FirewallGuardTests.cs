using System.Net;
using System.Text.Json;
using Azure;
using Kilian.Import.Azure;
using Kilian.Import.Cli;
using Kilian.Import.Tests.Support;

namespace Kilian.Import.Tests.Azure;

/// <summary>
/// The firewall guard (FR-020b, research R3) against an in-memory rule store. No Azure and no SQL Server are involved.
/// </summary>
public sealed class FirewallGuardTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 9, 14, 30, 0, TimeSpan.FromHours(1));
    private static readonly IPAddress ClientIp = IPAddress.Parse("203.0.113.7");
    private const string RuleName = "kilian-import-20261109143000";

    private static FakeFirewallRuleStore ExistingRules() => new FakeFirewallRuleStore()
        .With("office", "198.51.100.1", "198.51.100.1")
        .With("vpn", "192.0.2.0", "192.0.2.255");

    private static IReadOnlyList<FirewallRule> OriginalRules =>
    [
        new("office", "198.51.100.1", "198.51.100.1"),
        new("vpn", "192.0.2.0", "192.0.2.255"),
    ];

    private static string Snapshot(TempFolder folder) => Path.Combine(folder.Path, "bericht.txt.firewall.json");

    private static string ReportPath(TempFolder folder) => Path.Combine(folder.Path, "bericht.txt");

    [Fact]
    public async Task SnapshotIsWrittenBeforeAnyChangeAndContainsEveryRule()
    {
        using var folder = new TempFolder();
        var store = ExistingRules();
        var snapshotExistedAtFirstWrite = false;
        store.OnWrite = _ => snapshotExistedAtFirstWrite = File.Exists(Snapshot(folder));

        await FirewallGuard.OpenAsync(store, Snapshot(folder), ClientIp, Now, TextWriter.Null, CancellationToken.None);

        Assert.True(snapshotExistedAtFirstWrite);
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(Snapshot(folder)));
        var rules = document.RootElement.GetProperty("rules").EnumerateArray()
            .Select(rule => (Name: rule.GetProperty("name").GetString(), Start: rule.GetProperty("startIp").GetString(), End: rule.GetProperty("endIp").GetString()))
            .ToList();
        Assert.Equal(2, rules.Count);
        Assert.Contains(("office", "198.51.100.1", "198.51.100.1"), rules);
        Assert.Contains(("vpn", "192.0.2.0", "192.0.2.255"), rules);
    }

    [Fact]
    public async Task RuleForTheClientIpIsAdded()
    {
        using var folder = new TempFolder();
        var store = ExistingRules();

        await FirewallGuard.OpenAsync(store, Snapshot(folder), ClientIp, Now, TextWriter.Null, CancellationToken.None);

        Assert.Contains(new FirewallRule(RuleName, "203.0.113.7", "203.0.113.7"), store.Rules);
        Assert.Equal(RuleName, FirewallGuard.RuleNameFor(Now));
    }

    [Fact]
    public async Task RestoreDeletesRecreatesAndResetsToTheSnapshot()
    {
        using var folder = new TempFolder();
        var store = ExistingRules();
        var snapshot = await FirewallGuard.OpenAsync(store, Snapshot(folder), ClientIp, Now, TextWriter.Null, CancellationToken.None);

        // Changes made by someone else (or the run) after the snapshot: an extra rule, a deleted rule, a changed rule.
        store.With("extra", "192.0.2.9", "192.0.2.9");
        await store.DeleteAsync("vpn", CancellationToken.None);
        store.With("office", "198.51.100.99", "198.51.100.99");

        await FirewallGuard.RestoreAsync(store, snapshot, CancellationToken.None);

        Assert.Equal(OriginalRules, store.Rules);
    }

    [Fact]
    public async Task RestoreFromFileRestoresTheStoreFromTheSnapshotFile()
    {
        using var folder = new TempFolder();
        var store = ExistingRules();
        await FirewallGuard.OpenAsync(store, Snapshot(folder), ClientIp, Now, TextWriter.Null, CancellationToken.None);
        store.With("other", "192.0.2.5", "192.0.2.5");

        var exitCode = await FirewallGuard.RestoreFromFileAsync(store, Snapshot(folder), TextWriter.Null, CancellationToken.None);

        Assert.Equal(ExitCodes.Ok, exitCode);
        Assert.Equal(OriginalRules, store.Rules);
    }

    [Fact]
    public async Task RestoreRunsAfterSuccess()
    {
        using var folder = new TempFolder();
        var store = ExistingRules();

        var exitCode = await FirewallGuard.RunGuardedAsync(
            store, Snapshot(folder), ReportPath(folder), ClientIp, Now,
            _ => Task.FromResult(ExitCodes.Ok), TextWriter.Null, CancellationToken.None);

        Assert.Equal(ExitCodes.Ok, exitCode);
        Assert.Equal(OriginalRules, store.Rules);
    }

    [Theory]
    [InlineData(ExitCodes.Blocked)]
    [InlineData(ExitCodes.Precondition)]
    [InlineData(ExitCodes.Failure)]
    public async Task RestoreRunsAfterBlockingFindingsAndFailures(int runExitCode)
    {
        using var folder = new TempFolder();
        var store = ExistingRules();

        var exitCode = await FirewallGuard.RunGuardedAsync(
            store, Snapshot(folder), ReportPath(folder), ClientIp, Now,
            _ => Task.FromResult(runExitCode), TextWriter.Null, CancellationToken.None);

        Assert.Equal(runExitCode, exitCode);
        Assert.Equal(OriginalRules, store.Rules);
    }

    [Fact]
    public async Task RestoreRunsAfterACancellation()
    {
        using var folder = new TempFolder();
        var store = ExistingRules();
        using var cancellation = new CancellationTokenSource();

        var exitCode = await FirewallGuard.RunGuardedAsync(
            store, Snapshot(folder), ReportPath(folder), ClientIp, Now,
            async ct =>
            {
                cancellation.Cancel();
                await Task.Delay(Timeout.Infinite, ct);
                return ExitCodes.Ok;
            },
            TextWriter.Null,
            cancellation.Token);

        Assert.Equal(ExitCodes.Cancelled, exitCode);
        Assert.Equal(OriginalRules, store.Rules);
    }

    [Fact]
    public async Task RestoreRunsWhenTheRunThrowsAndTheExceptionIsRethrown()
    {
        using var folder = new TempFolder();
        var store = ExistingRules();

        await Assert.ThrowsAsync<InvalidOperationException>(() => FirewallGuard.RunGuardedAsync(
            store, Snapshot(folder), ReportPath(folder), ClientIp, Now,
            _ => throw new InvalidOperationException("boom"), TextWriter.Null, CancellationToken.None));

        Assert.Equal(OriginalRules, store.Rules);
    }

    [Theory]
    [InlineData(ExitCodes.Ok)]
    [InlineData(ExitCodes.Blocked)]
    [InlineData(ExitCodes.Failure)]
    public async Task FailedRestoreWinsOverEveryOtherExitCode(int runExitCode)
    {
        using var folder = new TempFolder();
        var store = ExistingRules();
        File.WriteAllText(ReportPath(folder), "KILIAN Datenübernahme – Übernahme\n");
        var console = new StringWriter();

        var exitCode = await FirewallGuard.RunGuardedAsync(
            store, Snapshot(folder), ReportPath(folder), ClientIp, Now,
            ct =>
            {
                // Writes stop working during the run, so the restore cannot succeed.
                store.WriteFailure = new RequestFailedException(500, "service unavailable");
                return Task.FromResult(runExitCode);
            },
            console,
            CancellationToken.None);

        Assert.Equal(ExitCodes.FirewallRestoreFailed, exitCode);

        var text = console.ToString();
        Assert.Contains(Snapshot(folder), text);
        Assert.Contains("restore-firewall", text);

        var report = await File.ReadAllTextAsync(ReportPath(folder));
        Assert.StartsWith("KILIAN Datenübernahme", report);
        Assert.Contains(Snapshot(folder), report);
        Assert.Contains("restore-firewall", report);
    }

    [Fact]
    public async Task RestoreRunsWhenTheRuleCannotBeAddedWithAServerError()
    {
        using var folder = new TempFolder();
        var store = ExistingRules();
        store.CreateFailure = new RequestFailedException(500, "internal server error");
        // The failed create still left a rule behind on the server.
        store.OnWrite = name =>
        {
            if (name == RuleName)
            {
                store.With("half-applied", "203.0.113.7", "203.0.113.7");
            }
        };
        var console = new StringWriter();

        var exitCode = await FirewallGuard.RunGuardedAsync(
            store, Snapshot(folder), ReportPath(folder), ClientIp, Now,
            _ => Task.FromResult(ExitCodes.Ok), console, CancellationToken.None);

        Assert.Equal(ExitCodes.Failure, exitCode);
        Assert.Equal(OriginalRules, store.Rules);
        Assert.DoesNotContain("restore-firewall", console.ToString());
    }

    [Fact]
    public async Task FailedRestoreAfterAFailedRuleCreateIsExitCodeFourWithTheSnapshotNamed()
    {
        using var folder = new TempFolder();
        var store = ExistingRules();
        File.WriteAllText(ReportPath(folder), "KILIAN Datenübernahme – Übernahme\n");
        store.CreateFailure = new RequestFailedException(500, "internal server error");
        store.OnWrite = name =>
        {
            if (name == RuleName)
            {
                // The rule is half applied and the server stops answering list calls, so the restore cannot succeed either.
                store.With("half-applied", "203.0.113.7", "203.0.113.7");
                store.ListFailure = new RequestFailedException(500, "service unavailable");
            }
        };
        var console = new StringWriter();

        var exitCode = await FirewallGuard.RunGuardedAsync(
            store, Snapshot(folder), ReportPath(folder), ClientIp, Now,
            _ => Task.FromResult(ExitCodes.Ok), console, CancellationToken.None);

        Assert.Equal(ExitCodes.FirewallRestoreFailed, exitCode);
        Assert.Contains(Snapshot(folder), console.ToString());
        Assert.Contains("restore-firewall", console.ToString());
        var report = await File.ReadAllTextAsync(ReportPath(folder));
        Assert.Contains(Snapshot(folder), report);
        Assert.Contains("restore-firewall", report);
    }

    [Fact]
    public async Task AFailedListBeforeTheSnapshotChangesNothingAndNeedsNoRestore()
    {
        using var folder = new TempFolder();
        var store = ExistingRules();
        store.ListFailure = new RequestFailedException(500, "internal server error");
        var ran = false;

        var exitCode = await FirewallGuard.RunGuardedAsync(
            store, Snapshot(folder), ReportPath(folder), ClientIp, Now,
            _ =>
            {
                ran = true;
                return Task.FromResult(ExitCodes.Ok);
            },
            TextWriter.Null, CancellationToken.None);

        Assert.Equal(ExitCodes.Failure, exitCode);
        Assert.False(ran);
        Assert.False(File.Exists(Snapshot(folder)));
        Assert.Equal(OriginalRules, store.Rules);
    }

    [Theory]
    [MemberData(nameof(RefusedAccess))]
    public async Task RefusedListOrCreateIsExitCodeTwoAndRunsNothing(string operation, Exception refusal)
    {
        using var folder = new TempFolder();
        var store = ExistingRules();
        if (operation == "list")
        {
            store.ListFailure = refusal;
        }
        else
        {
            store.CreateFailure = refusal;
        }

        var console = new StringWriter();
        var ran = false;

        var exitCode = await FirewallGuard.RunGuardedAsync(
            store, Snapshot(folder), ReportPath(folder), ClientIp, Now,
            _ =>
            {
                ran = true;
                return Task.FromResult(ExitCodes.Ok);
            },
            console,
            CancellationToken.None);

        Assert.Equal(ExitCodes.Precondition, exitCode);
        Assert.False(ran);
        Assert.Contains("fehlende Berechtigung Microsoft.Sql/servers/firewallRules/write", console.ToString());
        Assert.Equal(OriginalRules, store.Rules);
    }

    public static IEnumerable<object[]> RefusedAccess()
    {
        yield return ["list", new RequestFailedException(403, "AuthorizationFailed")];
        yield return ["list", new UnauthorizedAccessException("denied")];
        yield return ["create", new RequestFailedException(403, "AuthorizationFailed")];
        yield return ["create", new UnauthorizedAccessException("denied")];
    }
}
