namespace Kilian.Api.Printers;

/// <summary>In-memory credential store for E2E and integration tests (<c>Printers:CredentialStore = Test</c>).</summary>
public sealed class TestPrinterCredentials : IPrinterCredentialStore
{
    private readonly object _gate = new();
    private IReadOnlyList<KeyCredential> _last = [];
    private int _calls;

    /// <summary>The list written last; empty before the first call.</summary>
    public IReadOnlyList<KeyCredential> Last
    {
        get
        {
            lock (_gate)
            {
                return _last;
            }
        }
    }

    /// <summary>How many times <see cref="ReplaceAllAsync"/> was called, failed calls included.</summary>
    public int Calls
    {
        get
        {
            lock (_gate)
            {
                return _calls;
            }
        }
    }

    /// <summary>When set, the next calls throw this exception instead of storing (to test the Graph failure path); <c>null</c> stores again.</summary>
    public Exception? Failure { get; set; }

    /// <inheritdoc />
    public Task ReplaceAllAsync(IReadOnlyList<KeyCredential> credentials, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _calls++;
            if (Failure is { } failure)
            {
                throw failure;
            }

            _last = credentials.ToArray();
        }

        return Task.CompletedTask;
    }
}
