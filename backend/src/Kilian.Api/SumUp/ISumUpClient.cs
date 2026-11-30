
namespace Kilian.Api.SumUp;

/// <summary>
/// The only code that talks to SumUp (contracts/sumup.md). Every call returns a <see cref="SumUpResult{T}"/>; SumUp texts are logged and
/// never returned. No call runs inside a database transaction (010 R15).
/// </summary>
public interface ISumUpClient
{
    /// <summary>Pairs a Solo with its pairing code (<c>POST …/readers</c>).</summary>
    Task<SumUpResult<SumUpReader>> PairReaderAsync(string pairingCode, string name, CancellationToken cancellationToken);

    /// <summary>Renames a paired reader.</summary>
    Task<SumUpResult<bool>> RenameReaderAsync(string readerId, string name, CancellationToken cancellationToken);

    /// <summary>Unpairs a reader. A 404 counts as removed.</summary>
    Task<SumUpResult<bool>> DeleteReaderAsync(string readerId, CancellationToken cancellationToken);

    /// <summary>Enables the menu lock with the passcode (<c>PATCH …/settings</c>).</summary>
    Task<SumUpResult<bool>> SetMenuLockAsync(string readerId, string passcode, CancellationToken cancellationToken);

    /// <summary>The reader status (<c>GET …/status</c>); a GET, retried once on 429/5xx.</summary>
    Task<SumUpResult<ReaderStatus>> GetStatusAsync(string readerId, CancellationToken cancellationToken);

    /// <summary>Starts a card checkout on the reader.</summary>
    Task<SumUpResult<SumUpCheckout>> CreateCheckoutAsync(string readerId, CheckoutRequest request, CancellationToken cancellationToken);

    /// <summary>The status of a checkout; a GET, retried once on 429/5xx.</summary>
    Task<SumUpResult<SumUpCheckoutState>> GetCheckoutAsync(string readerId, string checkoutId, CancellationToken cancellationToken);

    /// <summary>Terminates the reader's current action (abort, timeout). The outcome comes from <see cref="GetCheckoutAsync"/>.</summary>
    Task<SumUpResult<bool>> TerminateAsync(string readerId, CancellationToken cancellationToken);

    /// <summary>Finds a transaction by client transaction id; <c>Value</c> is <c>null</c> when SumUp has none.</summary>
    Task<SumUpResult<SumUpTransaction?>> FindTransactionAsync(string clientTransactionId, CancellationToken cancellationToken);

    /// <summary>Refunds a transaction in full.</summary>
    Task<SumUpResult<bool>> RefundAsync(string transactionId, CancellationToken cancellationToken);
}
