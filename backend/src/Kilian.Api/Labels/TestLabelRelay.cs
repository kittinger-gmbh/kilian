using Kilian.Api.Hosting.TestAuth;

namespace Kilian.Api.Labels;

/// <summary>
/// The relay of the integration and E2E tests (<c>LabelPrinting:Relay = Test</c>, refused at startup unless the test-auth switch is on). It
/// reports the connector as online. A ring goes to the in-process <see cref="FakeLabelConnector"/> (E2E); integration tests turn it off
/// and play the connector themselves over HTTP.
/// </summary>
public sealed class TestLabelRelay(FakeLabelConnector connector) : ILabelRelay
{
    public Task<bool> IsConnectorOnlineAsync(CancellationToken cancellationToken) => Task.FromResult(true);

    public Task RingAsync(Guid jobId, CancellationToken cancellationToken)
    {
        connector.Ring(jobId);
        return Task.CompletedTask;
    }

    public Task<Uri?> ConnectUrlAsync(CancellationToken cancellationToken) =>
        Task.FromResult<Uri?>(new Uri("wss://test.invalid/client/hubs/labels?access_token=test"));
}
