using System.Text.Json;
using Azure;
using Kilian.Import.Azure;
using Kilian.Import.Cli;
using Kilian.Import.Tests.Support;

namespace Kilian.Import.Tests.Azure;

/// <summary>
/// The Entra administrator guard against an in-memory store: the signed-in user is administrator during the run and the previous
/// state is back afterwards. No Azure and no SQL Server are involved.
/// </summary>
public sealed class EntraAdminGuardTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 9, 14, 30, 0, TimeSpan.FromHours(1));
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly EntraAdmin User = new("bene@example.org", Guid.Parse("22222222-2222-2222-2222-222222222222"), Tenant);
    private static readonly EntraAdmin Previous = new("admin@example.org", Guid.Parse("33333333-3333-3333-3333-333333333333"), Tenant);

    private static string Snapshot(TempFolder folder) => Path.Combine(folder.Path, "bericht.txt.admin.json");

    private static string ReportPath(TempFolder folder) => Path.Combine(folder.Path, "bericht.txt");

    private static Task<int> Guard(
        FakeEntraAdminStore store,
        TempFolder folder,
        Func<CancellationToken, Task<int>> run,
        TextWriter? console = null,
        CancellationToken cancellationToken = default) =>
        EntraAdminGuard.RunGuardedAsync(store, Snapshot(folder), ReportPath(folder), User, Now, run, console ?? TextWriter.Null, cancellationToken);

    [Fact]
    public async Task UserIsAdministratorDuringTheRunAndThePreviousOneIsBackAfterSuccess()
    {
        using var folder = new TempFolder();
        var store = new FakeEntraAdminStore { Current = Previous };
        EntraAdmin? during = null;
        var console = new StringWriter();

        var exitCode = await Guard(store, folder, _ =>
        {
            during = store.Current;
            return Task.FromResult(ExitCodes.Ok);
        }, console);

        Assert.Equal(ExitCodes.Ok, exitCode);
        Assert.Equal(User, during);
        Assert.Equal(Previous, store.Current);
        Assert.False(File.Exists(Snapshot(folder)));
        var text = console.ToString();
        Assert.Contains("bisheriger Administrator admin@example.org gesichert", text, StringComparison.Ordinal);
        Assert.Contains("bene@example.org als Administrator des Servers gesetzt", text, StringComparison.Ordinal);
        Assert.Contains("admin@example.org wiederhergestellt", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SnapshotIsWrittenBeforeTheFirstChangeAndHoldsLoginSidAndTenant()
    {
        using var folder = new TempFolder();
        var store = new FakeEntraAdminStore { Current = Previous };
        string? snapshotText = null;
        store.OnWrite = () => snapshotText ??= File.Exists(Snapshot(folder)) ? File.ReadAllText(Snapshot(folder)) : "";

        await Guard(store, folder, _ => Task.FromResult(ExitCodes.Ok));

        Assert.NotNull(snapshotText);
        using var document = JsonDocument.Parse(snapshotText);
        var previous = document.RootElement.GetProperty("previous");
        Assert.Equal("admin@example.org", previous.GetProperty("login").GetString());
        Assert.Equal(Previous.Sid, previous.GetProperty("sid").GetGuid());
        Assert.Equal(Tenant, previous.GetProperty("tenantId").GetGuid());
    }

    [Theory]
    [InlineData(ExitCodes.Blocked)]
    [InlineData(ExitCodes.Precondition)]
    [InlineData(ExitCodes.Failure)]
    public async Task PreviousAdministratorIsBackAfterBlockingFindingsAndFailures(int runExitCode)
    {
        using var folder = new TempFolder();
        var store = new FakeEntraAdminStore { Current = Previous };

        var exitCode = await Guard(store, folder, _ => Task.FromResult(runExitCode));

        Assert.Equal(runExitCode, exitCode);
        Assert.Equal(Previous, store.Current);
    }

    [Fact]
    public async Task PreviousAdministratorIsBackWhenTheRunThrowsAndTheExceptionIsRethrown()
    {
        using var folder = new TempFolder();
        var store = new FakeEntraAdminStore { Current = Previous };

        await Assert.ThrowsAsync<InvalidOperationException>(() => Guard(store, folder, _ => throw new InvalidOperationException("boom")));

        Assert.Equal(Previous, store.Current);
    }

    [Fact]
    public async Task PreviousAdministratorIsBackAfterACancellation()
    {
        using var folder = new TempFolder();
        var store = new FakeEntraAdminStore { Current = Previous };
        using var cancellation = new CancellationTokenSource();

        var exitCode = await Guard(store, folder, async ct =>
        {
            cancellation.Cancel();
            await Task.Delay(Timeout.Infinite, ct);
            return ExitCodes.Ok;
        }, cancellationToken: cancellation.Token);

        Assert.Equal(ExitCodes.Cancelled, exitCode);
        Assert.Equal(Previous, store.Current);
        Assert.False(File.Exists(Snapshot(folder)));
    }

    [Fact]
    public async Task AlreadyAdministratorChangesNothingAndWritesNoSnapshot()
    {
        using var folder = new TempFolder();
        var store = new FakeEntraAdminStore { Current = User with { Login = "BENE@example.org" } };
        var ran = false;
        var console = new StringWriter();

        var exitCode = await Guard(store, folder, _ =>
        {
            ran = true;
            return Task.FromResult(ExitCodes.Ok);
        }, console);

        Assert.Equal(ExitCodes.Ok, exitCode);
        Assert.True(ran);
        Assert.Equal(0, store.Writes);
        Assert.False(File.Exists(Snapshot(folder)));
        Assert.Contains("bereits Administrator", console.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutAnAdministratorBeforeTheAdministratorIsRemovedAfterwards()
    {
        using var folder = new TempFolder();
        var store = new FakeEntraAdminStore { Current = null };
        EntraAdmin? during = null;
        var console = new StringWriter();

        var exitCode = await Guard(store, folder, _ =>
        {
            during = store.Current;
            return Task.FromResult(ExitCodes.Ok);
        }, console);

        Assert.Equal(ExitCodes.Ok, exitCode);
        Assert.Equal(User, during);
        Assert.Null(store.Current);
        Assert.False(File.Exists(Snapshot(folder)));
        Assert.Contains("bisheriger Administrator keiner gesichert", console.ToString(), StringComparison.Ordinal);
        Assert.Contains("hatte vor dem Lauf keinen", console.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutAnAdministratorBeforeTheSnapshotSaysNone()
    {
        using var folder = new TempFolder();
        var store = new FakeEntraAdminStore();
        string? snapshotText = null;
        store.OnWrite = () => snapshotText ??= File.ReadAllText(Snapshot(folder));

        await Guard(store, folder, _ => Task.FromResult(ExitCodes.Ok));

        using var document = JsonDocument.Parse(snapshotText!);
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("previous").ValueKind);
    }

    [Theory]
    [InlineData(ExitCodes.Ok)]
    [InlineData(ExitCodes.Blocked)]
    [InlineData(ExitCodes.Failure)]
    public async Task FailedRestoreWinsOverEveryOtherExitCodeAndNamesSnapshotAndCommand(int runExitCode)
    {
        using var folder = new TempFolder();
        var store = new FakeEntraAdminStore { Current = Previous };
        File.WriteAllText(ReportPath(folder), "KILIAN Datenübernahme – Übernahme\n");
        var console = new StringWriter();

        var exitCode = await Guard(store, folder, _ =>
        {
            // Writes stop working during the run, so the restore cannot succeed.
            store.SetFailure = new RequestFailedException(500, "service unavailable");
            return Task.FromResult(runExitCode);
        }, console);

        Assert.Equal(ExitCodes.FirewallRestoreFailed, exitCode);
        Assert.True(File.Exists(Snapshot(folder)));
        var text = console.ToString();
        Assert.Contains(Snapshot(folder), text, StringComparison.Ordinal);
        Assert.Contains("restore-admin --snapshot", text, StringComparison.Ordinal);
        var report = await File.ReadAllTextAsync(ReportPath(folder));
        Assert.StartsWith("KILIAN Datenübernahme", report, StringComparison.Ordinal);
        Assert.Contains(Snapshot(folder), report, StringComparison.Ordinal);
        Assert.Contains("restore-admin", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FailedRestoreWithoutAPreviousAdministratorAlsoNamesTheCommand()
    {
        using var folder = new TempFolder();
        var store = new FakeEntraAdminStore();
        var console = new StringWriter();

        var exitCode = await Guard(store, folder, _ =>
        {
            store.DeleteFailure = new RequestFailedException(500, "service unavailable");
            return Task.FromResult(ExitCodes.Ok);
        }, console);

        Assert.Equal(ExitCodes.FirewallRestoreFailed, exitCode);
        Assert.Contains("restore-admin", console.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChangeThatFailsAfterTheSnapshotIsRestoredAndTheRunIsNotStarted()
    {
        using var folder = new TempFolder();
        var store = new FakeEntraAdminStore { Current = Previous };
        store.OnWrite = () =>
        {
            if (store.Current == Previous)
            {
                // The first write is half applied on the server although the call fails.
                store.Current = User;
                store.SetFailure = new RequestFailedException(500, "internal server error");
            }
            else
            {
                store.SetFailure = null;
            }
        };
        var ran = false;

        var exitCode = await Guard(store, folder, _ =>
        {
            ran = true;
            return Task.FromResult(ExitCodes.Ok);
        });

        Assert.Equal(ExitCodes.Failure, exitCode);
        Assert.False(ran);
        Assert.Equal(Previous, store.Current);
    }

    [Theory]
    [MemberData(nameof(RefusedAccess))]
    public async Task RefusedReadOrChangeIsExitCodeTwoAndRunsNothing(string operation, Exception refusal)
    {
        using var folder = new TempFolder();
        var store = new FakeEntraAdminStore { Current = Previous };
        if (operation == "get")
        {
            store.GetFailure = refusal;
        }
        else
        {
            store.SetFailure = refusal;
        }

        var console = new StringWriter();
        var ran = false;

        var exitCode = await Guard(store, folder, _ =>
        {
            ran = true;
            return Task.FromResult(ExitCodes.Ok);
        }, console);

        Assert.Equal(ExitCodes.Precondition, exitCode);
        Assert.False(ran);
        Assert.Contains("fehlende Berechtigung Microsoft.Sql/servers/administrators/write", console.ToString(), StringComparison.Ordinal);
        Assert.Equal(Previous, store.Current);
        Assert.False(File.Exists(Snapshot(folder)));
        Assert.DoesNotContain("restore-admin", console.ToString(), StringComparison.Ordinal);
    }

    public static IEnumerable<object[]> RefusedAccess()
    {
        yield return ["get", new RequestFailedException(403, "AuthorizationFailed")];
        yield return ["get", new UnauthorizedAccessException("denied")];
        yield return ["set", new RequestFailedException(403, "AuthorizationFailed")];
        yield return ["set", new UnauthorizedAccessException("denied")];
    }

    [Fact]
    public async Task RestoreFromFileRestoresThePreviousAdministrator()
    {
        using var folder = new TempFolder();
        var store = new FakeEntraAdminStore { Current = User };
        await File.WriteAllTextAsync(
            Snapshot(folder),
            $$"""{ "savedAt": "2026-11-09T14:30:00+01:00", "previous": { "login": "admin@example.org", "sid": "{{Previous.Sid}}", "tenantId": "{{Tenant}}" } }""");

        var exitCode = await EntraAdminGuard.RestoreFromFileAsync(store, Snapshot(folder), TextWriter.Null, CancellationToken.None);

        Assert.Equal(ExitCodes.Ok, exitCode);
        Assert.Equal(Previous, store.Current);
    }

    [Fact]
    public async Task RestoreFromFileWithoutPreviousRemovesTheAdministrator()
    {
        using var folder = new TempFolder();
        var store = new FakeEntraAdminStore { Current = User };
        await File.WriteAllTextAsync(Snapshot(folder), """{ "savedAt": "2026-11-09T14:30:00+01:00", "previous": null }""");

        var exitCode = await EntraAdminGuard.RestoreFromFileAsync(store, Snapshot(folder), TextWriter.Null, CancellationToken.None);

        Assert.Equal(ExitCodes.Ok, exitCode);
        Assert.Null(store.Current);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "savedAt": "2026-11-09T14:30:00+01:00" }""")]
    [InlineData("kein json")]
    public async Task UnusableSnapshotFileChangesNothing(string content)
    {
        using var folder = new TempFolder();
        var store = new FakeEntraAdminStore { Current = User };
        await File.WriteAllTextAsync(Snapshot(folder), content);

        var exitCode = await EntraAdminGuard.RestoreFromFileAsync(store, Snapshot(folder), TextWriter.Null, CancellationToken.None);

        Assert.Equal(ExitCodes.Precondition, exitCode);
        Assert.Equal(User, store.Current);
        Assert.Equal(0, store.Writes);
    }

    [Fact]
    public async Task MissingSnapshotFileIsExitCodeTwo()
    {
        using var folder = new TempFolder();
        var store = new FakeEntraAdminStore { Current = User };

        var exitCode = await EntraAdminGuard.RestoreFromFileAsync(store, Snapshot(folder), TextWriter.Null, CancellationToken.None);

        Assert.Equal(ExitCodes.Precondition, exitCode);
        Assert.Equal(0, store.Writes);
    }
}
