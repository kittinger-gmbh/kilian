namespace Kilian.Api.Labels;

/// <summary>
/// The relay of the integration and E2E tests (<c>LabelPrinting:Relay = Test</c>, refused at startup without the test-auth switch). It
/// reports the connector as online and rings nothing: the tests (or the E2E fake connector) play the connector over HTTP.
/// </summary>
public sealed class TestLabelRelay : ILabelRelay
{
    public Task<bool> IsConnectorOnlineAsync(CancellationToken cancellationToken) => Task.FromResult(true);

    public Task RingAsync(Guid jobId, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<Uri?> ConnectUrlAsync(CancellationToken cancellationToken) =>
        Task.FromResult<Uri?>(new Uri("wss://test.invalid/client/hubs/labels?access_token=test"));
}
