using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Labels;

/// <summary>One relay-enabled host (test relay, E2E test auth) for a whole test class, through <c>IClassFixture</c>.</summary>
public sealed class LabelRelayFixture : IDisposable
{
    public KilianFactory Factory { get; } = LabelApi.NewRelayFactory();

    public void Dispose() => Factory.Dispose();
}
