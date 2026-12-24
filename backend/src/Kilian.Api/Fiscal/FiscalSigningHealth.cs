namespace Kilian.Api.Fiscal;

/// <summary>What the last call of this host to the cloud cashbox showed (research R26). It is the in-memory side of the connection status of T129.</summary>
public enum FiscalCallOutcome
{
    /// <summary>No call yet since the start.</summary>
    Unknown,

    /// <summary>The cloud answered and accepted the credentials.</summary>
    Ok,

    /// <summary>No answer: network, TLS, timeout or a 5xx.</summary>
    Unreachable,

    /// <summary>401 or 403.</summary>
    CredentialsRejected,
}

/// <summary>
/// The outcome of the last call of <see cref="FiscalSigningWorker"/> to the cloud cashbox, with the time and the HTTP status (no secret, no body). One instance per host; written by the
/// worker, read by the 3 s rule (<see cref="Cause"/>) and, with T129, by the status endpoint.
/// </summary>
public sealed class FiscalSigningHealth
{
    /// <summary>The cause of an outage receipt: signing is not set up.</summary>
    public const string CauseNotConfigured = "fiscalNotConfigured";

    /// <summary>The cause of an outage receipt: the cloud did not answer in time although nothing is known to be wrong.</summary>
    public const string CauseTimeout = "fiscalTimeout";

    /// <summary>The cause of an outage receipt: the last call got no answer.</summary>
    public const string CauseUnreachable = "fiscalUnreachable";

    /// <summary>The cause of an outage receipt: the cloud rejected the credentials.</summary>
    public const string CauseCredentialsRejected = "credentialsRejected";

    private readonly object _lock = new();
    private FiscalCallOutcome _outcome;
    private DateTimeOffset? _at;
    private int? _httpStatus;

    /// <summary>The outcome of the last call.</summary>
    public FiscalCallOutcome Outcome
    {
        get
        {
            lock (_lock)
            {
                return _outcome;
            }
        }
    }

    /// <summary>When the last call ended; <c>null</c> before the first one.</summary>
    public DateTimeOffset? At
    {
        get
        {
            lock (_lock)
            {
                return _at;
            }
        }
    }

    /// <summary>The HTTP status of the last call when the cloud answered.</summary>
    public int? HttpStatus
    {
        get
        {
            lock (_lock)
            {
                return _httpStatus;
            }
        }
    }

    /// <summary>Notes the outcome of a call.</summary>
    public void Record(FiscalCallOutcome outcome, DateTimeOffset at, int? httpStatus)
    {
        lock (_lock)
        {
            _outcome = outcome;
            _at = at;
            _httpStatus = httpStatus;
        }
    }

    /// <summary>The cause code the 3 s rule writes on an outage: what is known about the cloud at that moment.</summary>
    public string Cause(bool configured)
    {
        if (!configured)
        {
            return CauseNotConfigured;
        }

        return Outcome switch
        {
            FiscalCallOutcome.CredentialsRejected => CauseCredentialsRejected,
            FiscalCallOutcome.Unreachable => CauseUnreachable,
            _ => CauseTimeout,
        };
    }
}
