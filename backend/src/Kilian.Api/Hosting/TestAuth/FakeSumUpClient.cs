using System.Text.Json;
using Kilian.Api.SumUp;

namespace Kilian.Api.Hosting.TestAuth;

/// <summary>One call the fake SumUp client received: the operation, the reader it addressed and, for a checkout, its amount in cents.</summary>
public sealed record FakeSumUpCall(SumUpOperation Operation, string? ReaderId, long? Cents, string? ForeignTransactionId = null);

/// <summary>
/// The test double of <see cref="ISumUpClient"/> (contracts/sumup.md#test-double). It keeps readers, checkouts, transactions and refunds in
/// memory and answers with the results the real client gives; failures go through <see cref="SumUpError.Map"/>, so the codes are the same.
/// The outcome of a checkout follows its amount and the injected <see cref="TimeProvider"/>: whole euros are successful after
/// <see cref="SuccessDelay"/>, 11,00 and 42,55 fail, 0,99 stays pending. Registered only with test auth (default with <c>SumUp:UseFake</c>).
/// </summary>
public sealed class FakeSumUpClient(TimeProvider time) : ISumUpClient
{
    /// <summary>How long a checkout with a successful amount takes to become successful (fake clock).</summary>
    public static readonly TimeSpan SuccessDelay = TimeSpan.FromSeconds(2);

    /// <summary>The card brand every fake payment reports (feature 012, T075).</summary>
    public const string FakeCardType = "VISA";

    /// <summary>The last four digits every fake payment reports (feature 012, T075).</summary>
    public const string FakeCardLast4 = "4242";

    private const long DeclinedCents = 1_100;
    private const long SecondDeclinedCents = 4_255;
    private const long UnclearCents = 99;
    private const long NotRefundableCents = 1_300;
    private const string DefaultFailureReason = "fake declined";
    private const string DefaultFirmware = "2.0.0";
    private const string Online = "ONLINE";
    private const string Offline = "OFFLINE";
    private const string SuccessfulTransaction = "SUCCESSFUL";
    private const string RefundedTransaction = "REFUNDED";

    private static readonly SumUpCheckoutState PendingState = new(SumUpCheckoutStatus.Pending, null);

    private readonly object _gate = new();
    private readonly Dictionary<string, FakeReader> _readers = [];
    private readonly Dictionary<string, PairingOptions> _pairingOptions = [];
    private readonly Dictionary<string, FakeCheckout> _checkouts = [];
    private readonly Dictionary<string, FakeTransaction> _transactions = [];
    private readonly List<FakeSumUpCall> _calls = [];
    private readonly Dictionary<SumUpOperation, int> _injected = [];
    private long _sequence;

    /// <summary>Every call received so far, in order (for the assertions of the tests).</summary>
    public IReadOnlyList<FakeSumUpCall> Calls
    {
        get
        {
            lock (_gate)
            {
                return _calls.ToArray();
            }
        }
    }

    /// <summary>The passcode the menu lock of the reader was last set with (for the tests); <c>null</c> when none was set or the reader is unknown.</summary>
    public string? ReaderPasscode(string readerId)
    {
        lock (_gate)
        {
            return _readers.TryGetValue(readerId, out var reader) ? reader.Passcode : null;
        }
    }

    /// <summary>
    /// What the reader paired with <paramref name="pairingCode"/> gets: <paramref name="menuLockSupport"/> (<c>null</c> keeps the default
    /// <c>true</c>) and a one-shot menu lock failure <paramref name="failNext"/> (<c>READER_OFFLINE</c> or <c>READER_ACTION_FAILED</c>).
    /// </summary>
    public void SetPairingOptions(string pairingCode, bool? menuLockSupport, string? failNext)
    {
        lock (_gate)
        {
            _pairingOptions[pairingCode] = new PairingOptions(menuLockSupport, failNext);
        }
    }

    /// <summary>The codes <see cref="UpdateReader"/> accepts for <c>failNext</c>.</summary>
    public static bool IsLockFailureCode(string? code) => code is null or "READER_OFFLINE" or "READER_ACTION_FAILED";

    /// <summary>Whether a reader with this id is paired (in the fake).</summary>
    public bool HasReader(string readerId)
    {
        lock (_gate)
        {
            return _readers.ContainsKey(readerId);
        }
    }

    /// <summary>Adds a paired reader, online and idle (the seed of the terminals in tests). Replaces a reader with the same id.</summary>
    public void AddReader(string readerId, string name)
    {
        lock (_gate)
        {
            _readers[readerId] = new FakeReader { Id = readerId, Name = name };
        }
    }

    /// <summary>
    /// Sets what the fake reports: <c>status</c> (ONLINE or OFFLINE), <c>state</c>, whether the menu lock is supported
    /// (<paramref name="menuLockSupport"/>; <c>false</c> answers the lock request with 422 <c>UNSUPPORTED_FIRMWARE_VERSION</c>) and a one-shot
    /// failure of the next menu lock request (<paramref name="failNext"/>: <c>READER_OFFLINE</c> or <c>READER_ACTION_FAILED</c>); a <c>null</c> keeps
    /// the value. False when the reader is not paired.
    /// </summary>
    public bool UpdateReader(string readerId, string? status, string? state, bool? menuLockSupport = null, string? failNext = null)
    {
        lock (_gate)
        {
            if (!_readers.TryGetValue(readerId, out var reader))
            {
                return false;
            }

            reader.Status = status ?? reader.Status;
            reader.State = state ?? reader.State;
            reader.MenuLockSupport = menuLockSupport ?? reader.MenuLockSupport;
            reader.FailNext = failNext ?? reader.FailNext;
            return true;
        }
    }

    /// <summary>
    /// Resolves the pending checkout of the reader with <paramref name="status"/> (<see cref="SumUpCheckoutStatus.Successful"/> or
    /// <see cref="SumUpCheckoutStatus.Failed"/>). False when the reader has no pending checkout.
    /// </summary>
    public bool CompleteCheckout(string readerId, SumUpCheckoutStatus status, string? failureReason = null)
    {
        lock (_gate)
        {
            if (!_readers.TryGetValue(readerId, out var reader) || reader.Current is not { } checkout || Outcome(checkout).Status != SumUpCheckoutStatus.Pending)
            {
                return false;
            }

            checkout.Final = status;
            checkout.FailureReason = status == SumUpCheckoutStatus.Failed ? failureReason ?? DefaultFailureReason : null;
            return true;
        }
    }

    /// <summary>Makes the reader's current checkout report another total than the one requested (amount check of FR-029); <c>false</c> when none runs.</summary>
    public bool OverrideReportedAmount(string readerId, long cents)
    {
        lock (_gate)
        {
            if (!_readers.TryGetValue(readerId, out var reader) || reader.Current is not { } checkout)
            {
                return false;
            }

            checkout.ReportedCents = cents;
            return true;
        }
    }

    /// <summary>
    /// Marks the pending checkout of the reader as processing: it stays pending and <c>terminate</c> does not cancel it, until it is
    /// resolved by <see cref="CompleteCheckout"/>. False when the reader has no pending checkout.
    /// </summary>
    public bool MarkProcessing(string readerId)
    {
        lock (_gate)
        {
            if (!_readers.TryGetValue(readerId, out var reader) || reader.Current is not { } checkout || Outcome(checkout).Status != SumUpCheckoutStatus.Pending)
            {
                return false;
            }

            checkout.Processing = true;
            return true;
        }
    }

    /// <inheritdoc />
    public Task<SumUpResult<SumUpReader>> PairReaderAsync(string pairingCode, string name, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record(SumUpOperation.PairReader, null, null);
            if (!IsTestPairingCode(pairingCode) || _readers.Values.Any(reader => reader.PairingCode == pairingCode))
            {
                return Task.FromResult(Fail<SumUpReader>(SumUpOperation.PairReader, 404));
            }

            var id = "rdr_fake_" + pairingCode;
            _pairingOptions.TryGetValue(pairingCode, out var options);
            _readers[id] = new FakeReader
            {
                Id = id,
                Name = name,
                PairingCode = pairingCode,
                MenuLockSupport = options?.MenuLockSupport ?? true,
                FailNext = options?.FailNext,
            };
            return Task.FromResult(SumUpResult<SumUpReader>.Ok(new SumUpReader(id, "FAKE-" + pairingCode, "virtual-solo")));
        }
    }

    /// <inheritdoc />
    public Task<SumUpResult<bool>> RenameReaderAsync(string readerId, string name, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record(SumUpOperation.RenameReader, readerId, null);
            if (!_readers.TryGetValue(readerId, out var reader))
            {
                return Task.FromResult(Fail<bool>(SumUpOperation.RenameReader, 404));
            }

            reader.Name = name;
            return Task.FromResult(SumUpResult<bool>.Ok(true));
        }
    }

    /// <inheritdoc />
    public Task<SumUpResult<bool>> DeleteReaderAsync(string readerId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record(SumUpOperation.DeleteReader, readerId, null);
            if (!_readers.Remove(readerId))
            {
                return Task.FromResult(Fail<bool>(SumUpOperation.DeleteReader, 404));
            }

            return Task.FromResult(SumUpResult<bool>.Ok(true));
        }
    }

    /// <inheritdoc />
    public Task<SumUpResult<bool>> SetMenuLockAsync(string readerId, string passcode, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record(SumUpOperation.SetMenuLock, readerId, null);
            if (!_readers.TryGetValue(readerId, out var reader))
            {
                return Task.FromResult(Fail<bool>(SumUpOperation.SetMenuLock, 404));
            }

            if (IsOffline(reader))
            {
                return Task.FromResult(Fail<bool>(SumUpOperation.SetMenuLock, 422, "READER_OFFLINE"));
            }

            if (reader.FailNext is { } failure)
            {
                // One-shot: the next lock request fails for this reason, the one after is answered normally.
                reader.FailNext = null;
                return Task.FromResult(Fail<bool>(SumUpOperation.SetMenuLock, 422, failure));
            }

            if (!reader.MenuLockSupport)
            {
                return Task.FromResult(Fail<bool>(SumUpOperation.SetMenuLock, 422, "UNSUPPORTED_FIRMWARE_VERSION"));
            }

            reader.MenuLockEnabled = true;
            reader.Passcode = passcode;
            return Task.FromResult(SumUpResult<bool>.Ok(true));
        }
    }

    /// <inheritdoc />
    public Task<SumUpResult<ReaderStatus>> GetStatusAsync(string readerId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record(SumUpOperation.GetStatus, readerId, null);
            if (IsInjected(SumUpOperation.GetStatus, out var injectedStatus))
            {
                return Task.FromResult(Fail<ReaderStatus>(SumUpOperation.GetStatus, injectedStatus));
            }

            if (!_readers.TryGetValue(readerId, out var reader))
            {
                return Task.FromResult(Fail<ReaderStatus>(SumUpOperation.GetStatus, 404));
            }

            // A reader with a checkout waiting for the card shows WAITING_FOR_CARD (PROCESSING once the card is read), as SumUp
            // reports it; an explicitly set state (UpdateReader) is kept.
            var state = reader.State;
            if (state == "IDLE" && reader.Current is { } running && Outcome(running).Status == SumUpCheckoutStatus.Pending)
            {
                state = running.Processing ? "PROCESSING" : "WAITING_FOR_CARD";
            }

            var status = new ReaderStatus(reader.Status, state, reader.Firmware, null, "fake", time.GetUtcNow());
            return Task.FromResult(SumUpResult<ReaderStatus>.Ok(status));
        }
    }

    /// <inheritdoc />
    public Task<SumUpResult<SumUpCheckout>> CreateCheckoutAsync(string readerId, CheckoutRequest request, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record(SumUpOperation.CreateCheckout, readerId, request.Cents, request.ForeignTransactionId);
            if (IsInjected(SumUpOperation.CreateCheckout, out var injectedCreate))
            {
                return Task.FromResult(Fail<SumUpCheckout>(SumUpOperation.CreateCheckout, injectedCreate));
            }

            if (!_readers.TryGetValue(readerId, out var reader))
            {
                return Task.FromResult(Fail<SumUpCheckout>(SumUpOperation.CreateCheckout, 404));
            }

            if (IsOffline(reader))
            {
                return Task.FromResult(Fail<SumUpCheckout>(SumUpOperation.CreateCheckout, 422, "READER_OFFLINE"));
            }

            if (reader.Current is { } running && Outcome(running).Status == SumUpCheckoutStatus.Pending)
            {
                return Task.FromResult(Fail<SumUpCheckout>(SumUpOperation.CreateCheckout, 409, "READER_BUSY"));
            }

            var number = NextNumber();
            var checkout = new FakeCheckout
            {
                Id = "chk_fake_" + number,
                ReaderId = readerId,
                ClientTransactionId = "ctid_fake_" + number,
                Cents = request.Cents,
                CreatedAt = time.GetUtcNow(),
            };
            _checkouts[checkout.Id] = checkout;
            reader.Current = checkout;
            return Task.FromResult(SumUpResult<SumUpCheckout>.Ok(new SumUpCheckout(checkout.Id, checkout.ClientTransactionId)));
        }
    }

    /// <inheritdoc />
    public Task<SumUpResult<SumUpCheckoutState>> GetCheckoutAsync(string readerId, string checkoutId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record(SumUpOperation.GetCheckout, readerId, null);
            if (IsInjected(SumUpOperation.GetCheckout, out var injectedGet))
            {
                return Task.FromResult(Fail<SumUpCheckoutState>(SumUpOperation.GetCheckout, injectedGet));
            }

            if (!_readers.ContainsKey(readerId))
            {
                return Task.FromResult(Fail<SumUpCheckoutState>(SumUpOperation.GetCheckout, 404));
            }

            if (!_checkouts.TryGetValue(checkoutId, out var checkout) || checkout.ReaderId != readerId)
            {
                return Task.FromResult(Fail<SumUpCheckoutState>(SumUpOperation.GetCheckout, 404));
            }

            return Task.FromResult(SumUpResult<SumUpCheckoutState>.Ok(Outcome(checkout)));
        }
    }

    /// <inheritdoc />
    public Task<SumUpResult<bool>> TerminateAsync(string readerId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record(SumUpOperation.Terminate, readerId, null);
            if (!_readers.TryGetValue(readerId, out var reader))
            {
                return Task.FromResult(Fail<bool>(SumUpOperation.Terminate, 404));
            }

            if (IsOffline(reader))
            {
                return Task.FromResult(Fail<bool>(SumUpOperation.Terminate, 422, "READER_OFFLINE"));
            }

            if (reader.Current is { } checkout && !checkout.Processing && Outcome(checkout).Status == SumUpCheckoutStatus.Pending)
            {
                checkout.Cancelled = true;
            }

            return Task.FromResult(SumUpResult<bool>.Ok(true));
        }
    }

    /// <inheritdoc />
    public Task<SumUpResult<SumUpTransaction?>> FindTransactionAsync(string clientTransactionId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record(SumUpOperation.FindTransaction, null, null);
            if (IsInjected(SumUpOperation.FindTransaction, out var injectedFind))
            {
                return Task.FromResult(Fail<SumUpTransaction?>(SumUpOperation.FindTransaction, injectedFind));
            }

            var checkout = _checkouts.Values.FirstOrDefault(c => c.ClientTransactionId == clientTransactionId);
            if (checkout is null || Outcome(checkout).Status != SumUpCheckoutStatus.Successful)
            {
                return Task.FromResult(SumUpResult<SumUpTransaction?>.Ok(null));
            }

            var transaction = _transactions.Values.FirstOrDefault(t => t.ClientTransactionId == clientTransactionId);
            if (transaction is null)
            {
                var number = NextNumber();
                transaction = new FakeTransaction
                {
                    Id = "txn_fake_" + number,
                    Code = "FAKE" + number.ToString("D4", System.Globalization.CultureInfo.InvariantCulture),
                    ClientTransactionId = clientTransactionId,
                    Cents = checkout.Cents,
                    Timestamp = time.GetUtcNow(),
                    Status = SuccessfulTransaction,
                };
                _transactions[transaction.Id] = transaction;
            }

            // The fake terminal reports a Visa card ending in 4242 for every payment (feature 012, T075).
            var found = new SumUpTransaction(transaction.Id, transaction.Code, transaction.Status, transaction.Cents / 100m, transaction.Timestamp, FakeCardType, FakeCardLast4);
            return Task.FromResult(SumUpResult<SumUpTransaction?>.Ok(found));
        }
    }

    /// <inheritdoc />
    public Task<SumUpResult<bool>> RefundAsync(string transactionId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record(SumUpOperation.Refund, null, null);
            if (IsInjected(SumUpOperation.Refund, out var injectedRefund))
            {
                return Task.FromResult(Fail<bool>(SumUpOperation.Refund, injectedRefund));
            }

            if (!_transactions.TryGetValue(transactionId, out var transaction))
            {
                return Task.FromResult(Fail<bool>(SumUpOperation.Refund, 404));
            }

            if (transaction.Cents == NotRefundableCents)
            {
                return Task.FromResult(Fail<bool>(SumUpOperation.Refund, 403));
            }

            if (transaction.Status == RefundedTransaction)
            {
                return Task.FromResult(Fail<bool>(SumUpOperation.Refund, 409));
            }

            transaction.Status = RefundedTransaction;
            return Task.FromResult(SumUpResult<bool>.Ok(true));
        }
    }

    /// <summary>The outcome of a checkout now: a cancelled or resolved checkout keeps it, a processing one stays pending, otherwise the amount decides.</summary>
    private SumUpCheckoutState Outcome(FakeCheckout checkout)
    {
        if (checkout.Cancelled)
        {
            return new SumUpCheckoutState(SumUpCheckoutStatus.Cancelled, null, Reported(checkout));
        }

        if (checkout.Final is { } final)
        {
            return new SumUpCheckoutState(final, checkout.FailureReason, Reported(checkout));
        }

        if (checkout.Processing)
        {
            return PendingState;
        }

        return checkout.Cents switch
        {
            DeclinedCents or SecondDeclinedCents => new SumUpCheckoutState(SumUpCheckoutStatus.Failed, DefaultFailureReason, Reported(checkout)),
            UnclearCents => PendingState,
            _ => time.GetUtcNow() >= checkout.CreatedAt + SuccessDelay
                ? new SumUpCheckoutState(SumUpCheckoutStatus.Successful, null, Reported(checkout))
                : PendingState,
        };
    }

    private static decimal Reported(FakeCheckout checkout) => (checkout.ReportedCents ?? checkout.Cents) / 100m;

    private void Record(SumUpOperation operation, string? readerId, long? cents, string? foreignTransactionId = null) =>
        _calls.Add(new FakeSumUpCall(operation, readerId, cents, foreignTransactionId));

    /// <summary>Makes every following call of <paramref name="operation"/> fail with the HTTP <paramref name="status"/> (for example 503), like SumUp being down.</summary>
    public void InjectFailure(SumUpOperation operation, int status)
    {
        lock (_gate)
        {
            _injected[operation] = status;
        }
    }

    /// <summary>Removes every failure set by <see cref="InjectFailure"/>.</summary>
    public void ClearFailures()
    {
        lock (_gate)
        {
            _injected.Clear();
        }
    }

    private bool IsInjected(SumUpOperation operation, out int status) => _injected.TryGetValue(operation, out status);

    private long NextNumber() => ++_sequence;

    private static bool IsOffline(FakeReader reader) => reader.Status == Offline;

    /// <summary>The test pairing codes: <c>TEST</c> and four digits.</summary>
    private static bool IsTestPairingCode(string? code) =>
        code is { Length: 8 } && code.StartsWith("TEST", StringComparison.Ordinal) && code[4..].All(char.IsAsciiDigit);

    /// <summary>A SumUp failure as the real client maps it: the body carries the code like SumUp's <c>errors[0].code</c>.</summary>
    private static SumUpResult<T> Fail<T>(SumUpOperation operation, int status, string? code = null)
    {
        var body = code is null ? null : JsonSerializer.Serialize(new { errors = new[] { new { code } } });
        return SumUpResult<T>.Fail(SumUpError.Map(operation, status, body));
    }

    private sealed record PairingOptions(bool? MenuLockSupport, string? FailNext);

    private sealed class FakeReader
    {
        public required string Id { get; init; }

        public required string Name { get; set; }

        /// <summary>The pairing code the reader was paired with; <c>null</c> for readers added by tests.</summary>
        public string? PairingCode { get; init; }

        public string Status { get; set; } = Online;

        public string? State { get; set; } = "IDLE";

        /// <summary>A plain display string (the details page shows it); it never decides anything.</summary>
        public string? Firmware { get; set; } = DefaultFirmware;

        /// <summary>False answers the menu lock request with 422 <c>UNSUPPORTED_FIRMWARE_VERSION</c>.</summary>
        public bool MenuLockSupport { get; set; } = true;

        /// <summary>The failure code of the next menu lock request only (<c>READER_OFFLINE</c> or <c>READER_ACTION_FAILED</c>); <c>null</c> when none.</summary>
        public string? FailNext { get; set; }

        public bool MenuLockEnabled { get; set; }

        public string? Passcode { get; set; }

        public FakeCheckout? Current { get; set; }
    }

    private sealed class FakeCheckout
    {
        public required string Id { get; init; }

        public required string ReaderId { get; init; }

        public required string ClientTransactionId { get; init; }

        public required long Cents { get; init; }

        public required DateTimeOffset CreatedAt { get; init; }

        public bool Processing { get; set; }

        public bool Cancelled { get; set; }

        public SumUpCheckoutStatus? Final { get; set; }

        public long? ReportedCents { get; set; }

        public string? FailureReason { get; set; }
    }

    private sealed class FakeTransaction
    {
        public required string Id { get; init; }

        public required string Code { get; init; }

        public required string ClientTransactionId { get; init; }

        public required long Cents { get; init; }

        public required DateTimeOffset Timestamp { get; init; }

        public required string Status { get; set; }
    }
}
