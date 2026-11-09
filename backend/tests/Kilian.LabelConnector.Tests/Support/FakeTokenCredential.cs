using Azure.Core;

namespace Kilian.LabelConnector.Tests;

/// <summary>Issues tokens that live for <paramref name="lifetime"/>, and counts how often it was asked.</summary>
internal sealed class FakeTokenCredential(TimeProvider time, TimeSpan lifetime) : TokenCredential
{
    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    public List<string> Scopes { get; } = [];

    public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
        Issue(requestContext);

    public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
        ValueTask.FromResult(Issue(requestContext));

    private AccessToken Issue(TokenRequestContext requestContext)
    {
        var call = Interlocked.Increment(ref _calls);
        Scopes.Add(requestContext.Scopes[0]);
        return new AccessToken($"token-{call}", time.GetUtcNow() + lifetime);
    }
}
