using Kilian.Import.Azure;

namespace Kilian.Import.Tests.Azure;

/// <summary>The wait for a new firewall rule to take effect (no Azure involved).</summary>
public sealed class AzureImportTests
{
    [Fact]
    public async Task WaitStopsAtTheFirstSuccessfulProbe()
    {
        var calls = 0;

        var reachable = await AzureImport.WaitUntilAsync(_ => Task.FromResult(++calls == 3), 10, TimeSpan.Zero, CancellationToken.None);

        Assert.True(reachable);
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task WaitReportsEveryAttempt()
    {
        var reported = new List<(int Attempt, int Max)>();

        await AzureImport.WaitUntilAsync(_ => Task.FromResult(false), 3, TimeSpan.Zero, CancellationToken.None, (attempt, max) => reported.Add((attempt, max)));

        Assert.Equal(new[] { (1, 3), (2, 3), (3, 3) }, reported);
    }

    [Fact]
    public async Task WaitGivesUpAfterTheAttempts()
    {
        var calls = 0;

        var reachable = await AzureImport.WaitUntilAsync(_ => Task.FromResult(++calls < 0), 4, TimeSpan.Zero, CancellationToken.None);

        Assert.False(reachable);
        Assert.Equal(4, calls);
    }
}
