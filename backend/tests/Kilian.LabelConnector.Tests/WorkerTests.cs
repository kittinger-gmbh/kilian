using Kilian.LabelConnector;

namespace Kilian.LabelConnector.Tests;

public sealed class WorkerTests
{
    [Fact]
    public async Task Worker_CompletesWithoutError()
    {
        var worker = new Worker();

        await worker.StartAsync(CancellationToken.None);
        await worker.StopAsync(CancellationToken.None);
    }
}
