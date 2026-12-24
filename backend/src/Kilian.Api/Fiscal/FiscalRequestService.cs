using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kilian.Api.Data;
using Kilian.Api.Pos;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Fiscal;

/// <summary>The request to send next (contract <c>FiscalRequestDocument</c>): the exact body, the <c>x-operation-id</c> and the queue.</summary>
public sealed record FiscalRequestDocument(string Path, string Body, Guid OperationId, Guid QueueId, string Mode, int PendingAfter);

/// <summary>What the cloud cashbox answered for a request (contract <c>FiscalRequestResult</c>): an <c>answered</c> HTTP status with its body, or <c>unreachable</c>.</summary>
public sealed record FiscalResultInput(string Outcome, int? HttpStatus, string? Body, string? Reason)
{
    public const string AnsweredOutcome = "answered";

    public const string UnreachableOutcome = "unreachable";

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsAnswered => Outcome == AnsweredOutcome;

    /// <summary>The cloud answered with <paramref name="httpStatus"/> and <paramref name="body"/>.</summary>
    public static FiscalResultInput Answered(int httpStatus, string body) => new(AnsweredOutcome, httpStatus, body, null);

    /// <summary>There was no answer; <paramref name="reason"/> is a short code (at most 100 characters), never a message of the transport.</summary>
    public static FiscalResultInput Unreachable(string reason) => new(UnreachableOutcome, null, null, reason);
}

/// <summary>Why <see cref="FiscalRequestService.NextAsync"/> handed out nothing.</summary>
public enum FiscalNextWait
{
    /// <summary>A request was claimed.</summary>
    None,

    /// <summary>Nothing is pending in the queue.</summary>
    Empty,

    /// <summary>The head request is claimed by another worker (its lease of 30 s has not run out).</summary>
    Held,

    /// <summary>The head request was refused by the cloud less than <see cref="FiscalRequestService.FailedRequestPause"/> ago; nothing behind it is handed out.</summary>
    Paused,

    /// <summary>A pending receipt has no open request (logged as an error); nothing behind it is handed out.</summary>
    NoRequest,
}

/// <summary>
/// The outcome of <see cref="FiscalRequestService.NextAsync"/>. <see cref="ClaimedAt"/> is the lease stamp of the claimed request; <see cref="FiscalRequestService.ReleaseAsync"/>
/// gives the lease back only while that stamp is still on the row.
/// </summary>
public sealed record FiscalNextOutcome(bool QueueKnown, FiscalRequestDocument? Document, DateTimeOffset? ClaimedAt = null, FiscalNextWait Wait = FiscalNextWait.None);

/// <summary>The outcome of <see cref="FiscalRequestService.ResultAsync"/>.</summary>
public enum FiscalResultOutcome
{
    /// <summary>Stored, or already stored with the same content (idempotent repeat): 204.</summary>
    Stored,

    /// <summary>A different answer for a request that is already completed: 409.</summary>
    Conflict,

    /// <summary>No such operation: 404.</summary>
    NotFound,
}

/// <summary>
/// The fiscal request lifecycle (feature 012, T068, T088 and, since the switch to the cloud cashbox, T123; research R2, R5, R6, R26), called in process by
/// <see cref="FiscalSigningWorker"/>. A double-signed, lost or out-of-order receipt breaks the RKSV chain, so the rules here are strict and each is enforced by the database, not by the caller:
/// <list type="bullet">
/// <item>
/// <b>Order and single flight.</b> <see cref="NextAsync"/> always answers the pending receipt of the queue with the smallest <c>Number</c>. A receipt leaves
/// <c>Pending</c> only through <see cref="ResultAsync"/>, so no later request is ever claimed while an earlier one is open, however many replicas ask.
/// </item>
/// <item>
/// <b>The claim is a lease.</b> The head request is claimed by one conditional update (<c>HandedOutAt IS NULL OR HandedOutAt &lt; now - 30 s</c>, only while it is not completed); the
/// replica that gets 0 rows skips the queue. The lease is longer than the 10 s call, so two replicas never sign one queue at the same time. A lease that runs out during a very slow call
/// at worst sends the same body again with the same <c>x-operation-id</c>; the cloud answers with the stored result (<c>200</c>) and <see cref="ResultAsync"/> stores it once. A worker that
/// got no answer gives the lease back (<see cref="ReleaseAsync"/>) and waits by its own back-off. Nothing is locked while the cloud is called.
/// </item>
/// <item>
/// <b>Late mode.</b> A receipt that was printed as outage receipt (<c>OutageReceiptAt</c>) is never signed in time any more. <see cref="NextAsync"/> hands it out as a <c>lookup</c> request (flag
/// <c>8000</c>, operation id <c>UUIDv5(transactionId, "lookup")</c>) and, when the cloud has no such receipt, as a <c>late</c> request (flag <c>0001</c>, the original
/// <c>cbReceiptMoment</c>, <c>UUIDv5(transactionId, "late")</c>). Both are created lazily from the frozen original body. A <c>lookup</c> that finds the receipt signs it as <c>Signed</c> with the stored
/// response; a late request signs it as <c>SignedLate</c>. The answer of the original request is accepted only as a replay (<c>200</c>); a fresh signature (<c>201</c>) that arrives after the mark
/// is stored on the request but not accepted: the lookup that follows finds it.
/// </item>
/// <item>
/// <b>One transaction per result, in the lock order.</b> The result locks the <c>RegisterFiscalStates</c> row of the receipt's register and re-reads the request and receipt under that lock.
/// Two posts of one result serialize there: the second finds the request completed and is answered by comparing hashes. A result for an outage row also needs the register and its state first
/// (<c>Registers → RegisterStates → RegisterFiscalStates</c>, because the closing null receipt takes the next number): it takes them up front, and a result that finds only under the fiscal-state
/// lock that it needs them rolls back and starts again with them.
/// </item>
/// <item>
/// <b>Conditional completion.</b> The receipt changes from <c>Pending</c> by <c>UPDATE … WHERE Status = Pending</c>; <c>PendingCount</c> is decremented only when that
/// update changed a row. Nothing else ever rewrites a completed receipt.
/// </item>
/// <item>
/// <b>Outages</b> (<see cref="OutageService"/>): a response with the device-failure bit opens or joins an outage; a null receipt signed without it ends the open one unless outage rows are still
/// pending; when the last pending outage row of an "unreachable" outage is signed, the closing null receipt is recorded in the same transaction, once.
/// </item>
/// <item>
/// <b>No call out of the process while a transaction is open</b>: the service only reads and writes the database; the signal to the worker and the print signal follow the commit.
/// </item>
/// <item>
/// <b>A refused answer stops the loop.</b> After an answer that is not a signature (409, an unparsable or foreign response) the request stays pending and
/// <see cref="NextAsync"/> pauses for <see cref="FailedRequestPause"/> instead of claiming the same request in a tight loop. Nothing behind a stuck request is ever claimed.
/// </item>
/// </list>
/// Logs carry ids, modes and status codes only, never a body or a receipt text.
/// </summary>
public sealed class FiscalRequestService(
    KilianDbContext db,
    TimeProvider time,
    OutageService outages,
    FiscalNotifier notifier,
    ILogger<FiscalRequestService> logger)
{
    /// <summary>How long <c>next</c> holds back a request whose last answer was refused (not a signature, not "unreachable").</summary>
    public static readonly TimeSpan FailedRequestPause = TimeSpan.FromMinutes(5);

    /// <summary>The lease of a claim (<c>FiscalRequests.HandedOutAt</c>): longer than the 10 s call of <see cref="FiscalCloudClient"/>.</summary>
    public static readonly TimeSpan Lease = TimeSpan.FromSeconds(30);

    /// <summary>The <c>Status</c> values with which the cloud answers a lookup that found nothing (spike S1: 400 with a problem body; 200 with an error state): a body without a signature.</summary>
    private static readonly int[] LookupNotFoundStatuses = [200, 400, 404];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ------------------------------------------------------------------ next

    /// <summary>
    /// Claims the oldest pending request of <paramref name="queueId"/> for the caller (<c>Document</c>), or says why nothing is to be sent now (<c>Wait</c>); <c>QueueKnown = false</c> for a queue no
    /// register has. The claim is the conditional update of <c>HandedOutAt</c> described on the class: of several callers exactly one gets the document.
    /// </summary>
    public async Task<FiscalNextOutcome> NextAsync(Guid queueId, CancellationToken cancellationToken)
    {
        if (!await db.Registers.AsNoTracking().AnyAsync(r => r.FiscalQueueId == queueId, cancellationToken))
        {
            return new FiscalNextOutcome(false, null);
        }

        var head = await db.FiscalReceipts.AsNoTracking()
            .Where(r => r.QueueId == queueId && r.Status == FiscalReceiptStatus.Pending)
            .OrderBy(r => r.Number)
            .Select(r => new { r.TransactionId, r.Number, r.OutageReceiptAt })
            .FirstOrDefaultAsync(cancellationToken);
        if (head is null)
        {
            return new FiscalNextOutcome(true, null, Wait: FiscalNextWait.Empty);
        }

        var now = time.GetUtcNow();
        var request = head.OutageReceiptAt is null
            ? await ResolveRequestAsync(head.TransactionId, cancellationToken)
            : await ResolveLateRequestAsync(head.TransactionId, now, cancellationToken);
        if (request is null)
        {
            // Not a defect when another worker signed the head between the two reads: look again before shouting.
            if (!await db.FiscalReceipts.AsNoTracking().AnyAsync(r => r.TransactionId == head.TransactionId && r.Status == FiscalReceiptStatus.Pending, cancellationToken))
            {
                return new FiscalNextOutcome(true, null, Wait: FiscalNextWait.Empty);
            }

            // A pending receipt without an open request cannot be signed; say so loudly, claim nothing (and nothing behind it).
            logger.LogError("FiscalNoOpenRequest {QueueId} {TransactionId}", queueId, head.TransactionId);
            return new FiscalNextOutcome(true, null, Wait: FiscalNextWait.NoRequest);
        }

        if (request.HttpStatus is > 0 && request.HandedOutAt is { } lastAttempt && now - lastAttempt < FailedRequestPause)
        {
            logger.LogInformation("FiscalNext {QueueId} {OperationId} {Outcome}", queueId, request.OperationId, "paused");
            return new FiscalNextOutcome(true, null, Wait: FiscalNextWait.Paused);
        }

        // The claim: one conditional update. A completed request, or one claimed less than the lease ago, gives 0 rows.
        var leaseEdge = now - Lease;
        var claimed = await db.FiscalRequests
            .Where(r => r.OperationId == request.OperationId && r.CompletedAt == null && (r.HandedOutAt == null || r.HandedOutAt < leaseEdge))
            .ExecuteUpdateAsync(r => r.SetProperty(x => x.HandedOutAt, now), cancellationToken);
        if (claimed == 0)
        {
            logger.LogInformation("FiscalNext {QueueId} {OperationId} {Outcome}", queueId, request.OperationId, "held");
            return new FiscalNextOutcome(true, null, Wait: FiscalNextWait.Held);
        }

        var pendingAfter = await db.FiscalReceipts.AsNoTracking()
            .CountAsync(r => r.QueueId == queueId && r.Status == FiscalReceiptStatus.Pending && r.Number > head.Number, cancellationToken);
        var mode = ModeName(request.Mode);
        logger.LogInformation("FiscalNext {QueueId} {OperationId} {Mode} {PendingAfter}", queueId, request.OperationId, mode, pendingAfter);
        return new FiscalNextOutcome(true, new FiscalRequestDocument("sign", request.Body, request.OperationId, queueId, mode, pendingAfter), now);
    }

    /// <summary>
    /// Gives the lease of a claimed request back after a call that got no answer (unreachable, rate limited, credentials rejected), so the next attempt does not wait for it to run out.
    /// Conditional on the stamp of the claim: a lease that ran out and was claimed again by another worker is not touched.
    /// </summary>
    public async Task ReleaseAsync(Guid operationId, DateTimeOffset claimedAt, CancellationToken cancellationToken) =>
        await db.FiscalRequests
            .Where(r => r.OperationId == operationId && r.CompletedAt == null && r.HandedOutAt == claimedAt)
            .ExecuteUpdateAsync(r => r.SetProperty(x => x.HandedOutAt, (DateTimeOffset?)null), cancellationToken);

    /// <summary>The open request of a pending receipt that is not in late mode: the one not yet completed (the recorders insert the <c>Normal</c> request with the receipt).</summary>
    private async Task<FiscalRequest?> ResolveRequestAsync(Guid transactionId, CancellationToken cancellationToken) =>
        await db.FiscalRequests.AsNoTracking()
            .Where(r => r.TransactionId == transactionId && r.CompletedAt == null)
            .OrderBy(r => r.Mode)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// The request of a pending receipt in late mode (research R6): an open late request, else the lookup (created now when there is none, open until answered), and once the lookup is answered
    /// "not found" (a found one would have completed the receipt) the late request, created now. The original <c>Normal</c> request is not handed out any more, whatever its state; its answer is
    /// still accepted as a replay (<see cref="StoreAsync"/>).
    /// </summary>
    private async Task<FiscalRequest?> ResolveLateRequestAsync(Guid transactionId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var requests = await db.FiscalRequests.AsNoTracking().Where(r => r.TransactionId == transactionId).ToListAsync(cancellationToken);
        var normal = requests.FirstOrDefault(r => r.Mode == FiscalRequestMode.Normal);
        var lookup = requests.FirstOrDefault(r => r.Mode == FiscalRequestMode.Lookup);
        var late = requests.FirstOrDefault(r => r.Mode == FiscalRequestMode.Late);
        if (late is { CompletedAt: null })
        {
            return late;
        }

        if (normal is null)
        {
            return null;
        }

        if (lookup is null)
        {
            return await CreateExtraRequestAsync(normal, FiscalRequestMode.Lookup, now, cancellationToken);
        }

        if (lookup.CompletedAt is null)
        {
            return lookup;
        }

        return late is null ? await CreateExtraRequestAsync(normal, FiscalRequestMode.Late, now, cancellationToken) : null;
    }

    /// <summary>
    /// Inserts the lookup or late request of a receipt from its frozen original. The operation id is deterministic, so when two hosts create it at the same time the second insert violates the primary
    /// key and reads the first one's row instead.
    /// </summary>
    private async Task<FiscalRequest> CreateExtraRequestAsync(FiscalRequest normal, FiscalRequestMode mode, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var operationId = FiscalOperationIds.Of(normal.TransactionId, mode);
        var body = FiscalRequestBuilder.WithMode(normal.Body, mode);
        var row = new FiscalRequest
        {
            OperationId = operationId,
            TransactionId = normal.TransactionId,
            Mode = mode,
            Body = body,
            BodyHash = SHA256.HashData(Encoding.UTF8.GetBytes(body)),
            CreatedAt = now,
        };
        db.FiscalRequests.Add(row);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            db.ChangeTracker.Clear();
            return await db.FiscalRequests.AsNoTracking().SingleAsync(r => r.OperationId == operationId, cancellationToken);
        }

        db.ChangeTracker.Clear();
        return row;
    }

    // ------------------------------------------------------------------ result

    /// <summary>What a result collects inside its transaction and does after the commit: the outage changes to log and the doorbell and print signal of a closing null receipt.</summary>
    private sealed class ResultWork
    {
        public List<OutageChange> Changes { get; } = [];

        public FiscalNotice? Notice { get; set; }

        public void Add(OutageChange? change)
        {
            if (change is not null)
            {
                Changes.Add(change);
            }
        }
    }

    /// <summary>The receipt as the result reads it under the lock.</summary>
    private sealed record ReceiptInfo(
        Guid TransactionId,
        Guid RegisterId,
        Guid QueueId,
        int Number,
        FiscalReceiptStatus Status,
        DateTimeOffset? OutageReceiptAt,
        Guid? OutageId,
        TransactionKind Kind,
        DateTimeOffset RecordedAt);

    /// <summary>Stores the cloud cashbox's answer to <paramref name="operationId"/> and, for a signature, completes the receipt.</summary>
    public async Task<FiscalResultOutcome> ResultAsync(Guid operationId, FiscalResultInput answer, CancellationToken cancellationToken)
    {
        var located = await db.FiscalRequests.AsNoTracking()
            .Where(r => r.OperationId == operationId)
            .Join(db.FiscalReceipts.AsNoTracking(), r => r.TransactionId, receipt => receipt.TransactionId, (r, receipt) => new { receipt.TransactionId, receipt.RegisterId, receipt.OutageReceiptAt })
            .SingleOrDefaultAsync(cancellationToken);
        if (located is null)
        {
            return FiscalResultOutcome.NotFound;
        }

        // A result for an outage row may have to record the closing null receipt, which needs Registers → RegisterStates before RegisterFiscalStates. Only those results lock them up front.
        var withLedger = located.OutageReceiptAt is not null;
        var work = new ResultWork();
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            while (true)
            {
                db.ChangeTracker.Clear();
                work.Changes.Clear();
                work.Notice = null;
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

                LockedRegister? ledger = null;
                if (withLedger)
                {
                    ledger = await Pos.RegisterLedger.LockAsync(db, located.RegisterId, cancellationToken);
                }

                // The lock of the result (lock order: RegisterFiscalStates). A register without a state row cannot have signed receipts; it is logged and the
                // receipt is still completed, because the cloud cashbox has signed it.
                var state = await db.LockAsync<RegisterFiscalState>(located.RegisterId, cancellationToken);

                // Re-read under the lock: a concurrent post of the same result has committed by now, and the 3 s mark may have come in since the first look.
                var request = await db.FiscalRequests.AsNoTracking().SingleAsync(r => r.OperationId == operationId, cancellationToken);
                if (request.CompletedAt is not null)
                {
                    var repeated = Repeat(request, answer);
                    await transaction.CommitAsync(cancellationToken);
                    return repeated;
                }

                var receipt = await LoadReceiptAsync(request.TransactionId, cancellationToken);
                if (receipt.OutageReceiptAt is not null && !withLedger)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    withLedger = true;
                    continue;
                }

                var stored = await StoreAsync(request, receipt, state, ledger, answer, work, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return stored;
            }
        });

        foreach (var change in work.Changes)
        {
            outages.Log(change);
        }

        await notifier.NotifyAsync(work.Notice, cancellationToken);
        return outcome;
    }

    private async Task<ReceiptInfo> LoadReceiptAsync(Guid transactionId, CancellationToken cancellationToken) =>
        await (from f in db.FiscalReceipts.AsNoTracking()
               join t in db.RegisterTransactions.AsNoTracking() on f.TransactionId equals t.Id
               where f.TransactionId == transactionId
               select new ReceiptInfo(f.TransactionId, f.RegisterId, f.QueueId, f.Number, f.Status, f.OutageReceiptAt, f.OutageId, t.Kind, t.RecordedAt))
            .SingleAsync(cancellationToken);

    /// <summary>A result for a completed request: the same content is accepted (204), anything else is a conflict (409). Nothing is written.</summary>
    private FiscalResultOutcome Repeat(FiscalRequest request, FiscalResultInput answer)
    {
        var same = answer.IsAnswered
            && answer.HttpStatus is 200 or 201
            && answer.Body is not null
            && request.ResponseBody is not null
            && CryptographicOperations.FixedTimeEquals(Hash(answer.Body), Hash(request.ResponseBody));
        logger.LogInformation("FiscalResult {OperationId} {Outcome}", request.OperationId, same ? "repeated" : "conflict");
        return same ? FiscalResultOutcome.Stored : FiscalResultOutcome.Conflict;
    }

    private async Task<FiscalResultOutcome> StoreAsync(
        FiscalRequest request,
        ReceiptInfo receipt,
        RegisterFiscalState? state,
        LockedRegister? ledger,
        FiscalResultInput answer,
        ResultWork work,
        CancellationToken cancellationToken)
    {
        var operationId = request.OperationId;
        var registerId = receipt.RegisterId;
        if (!answer.IsAnswered)
        {
            // Unreachable: the request stays pending and open; the worker's back-off paces the next attempt. For a receipt that was printed as outage receipt it also opens or joins
            // the register's outage with the worker's reason (a receipt joins once).
            await RecordAnswerAsync(operationId, 0, null, cancellationToken);
            if (receipt.OutageReceiptAt is not null && receipt.Status == FiscalReceiptStatus.Pending && state is not null)
            {
                work.Add(await outages.OpenOrJoinAsync(
                    state,
                    receipt.TransactionId,
                    FiscalOutageKind.MiddlewareUnreachable,
                    answer.Reason,
                    counts: receipt.Kind != TransactionKind.Null,
                    receipt.RecordedAt,
                    cancellationToken));
            }

            logger.LogInformation("FiscalResult {OperationId} {Mode} {Outcome} {Reason}", operationId, ModeName(request.Mode), "unreachable", answer.Reason);
            return FiscalResultOutcome.Stored;
        }

        var status = answer.HttpStatus!.Value;
        var body = answer.Body!;
        var signedStatus = status is 200 or 201;
        if (!signedStatus && !(request.Mode == FiscalRequestMode.Lookup && LookupNotFoundStatuses.Contains(status)))
        {
            // 409 (the id was used with another body), 5xx and the rest are not a signature: pending stays pending.
            await RecordAnswerAsync(operationId, status, body, cancellationToken);
            logger.LogError("FiscalRequestRefused {OperationId} {Mode} {HttpStatus}", operationId, ModeName(request.Mode), status);
            return FiscalResultOutcome.Stored;
        }

        var cashBox = await db.Registers.AsNoTracking().Where(r => r.Id == registerId).Select(r => r.CashBoxIdentification).SingleAsync(cancellationToken);
        FiscalResponse response;
        try
        {
            response = FiscalResponseParser.Parse(body, cashBox, late: request.Mode == FiscalRequestMode.Late);
            EnsureFits(response);
            if (!signedStatus)
            {
                throw new FiscalResponseException("unexpectedSignature", "A lookup answered with a failure status and a signature.");
            }
        }
        catch (FiscalResponseException exception) when (request.Mode == FiscalRequestMode.Lookup
            && (exception.Code == "errorState" || (!signedStatus && exception.Code == "invalidResponse")))
        {
            // The cloud has no receipt with this reference: it answers an error state, or (spike S1) HTTP 400/404 with a problem body that has no ftState at all. The lookup is answered
            // and closed, the receipt stays pending and `next` hands out the late request.
            return await CloseWithoutSigningAsync(request, status, body, "notFound", cancellationToken);
        }
        catch (FiscalResponseException exception)
        {
            await RecordAnswerAsync(operationId, status, body, cancellationToken);
            logger.LogError("FiscalResponseRefused {OperationId} {Mode} {Code}", operationId, ModeName(request.Mode), exception.Code);
            return FiscalResultOutcome.Stored;
        }

        if (request.Mode == FiscalRequestMode.Normal && receipt.OutageReceiptAt is not null && receipt.Status == FiscalReceiptStatus.Pending && status == 201)
        {
            // The receipt was printed as outage receipt before this signature arrived: a fresh signature is not accepted in time. It is kept on the request; the lookup that
            // `next` hands out now finds it (R6).
            return await CloseWithoutSigningAsync(request, status, body, "deferred", cancellationToken);
        }

        var now = time.GetUtcNow();
        var earlierPending = await db.FiscalReceipts.AsNoTracking()
            .AnyAsync(r => r.QueueId == receipt.QueueId && r.Status == FiscalReceiptStatus.Pending && r.Number < receipt.Number, cancellationToken);
        string? texts = response.TextSignatures.Count == 0
            ? null
            : JsonSerializer.Serialize(response.TextSignatures.Select(t => new { caption = t.Caption, data = t.Data, format = t.Format, type = t.Type }), Json);
        var signedState = (long?)response.State;
        var signedAt = (DateTimeOffset?)now;
        var moment = (DateTimeOffset?)response.ReceiptMoment;

        // Conditional completion: only a receipt that is still Pending changes, and then exactly once.
        var completed = await db.FiscalReceipts
            .Where(r => r.TransactionId == request.TransactionId && r.Status == FiscalReceiptStatus.Pending)
            .ExecuteUpdateAsync(
                r => r.SetProperty(x => x.Status, response.Status)
                    .SetProperty(x => x.ReceiptIdentification, response.ReceiptIdentification)
                    .SetProperty(x => x.CashBoxIdentification, response.CashBoxIdentification)
                    .SetProperty(x => x.QrData, response.QrData)
                    .SetProperty(x => x.SignatureCaption, response.QrCaption)
                    .SetProperty(x => x.TextSignatures, texts)
                    .SetProperty(x => x.State, signedState)
                    .SetProperty(x => x.SignedAt, signedAt)
                    .SetProperty(x => x.ResponseMoment, moment),
                cancellationToken);

        // The request is closed whatever happened to the receipt: the cloud cashbox's answer is the record of what was sent and received.
        await db.FiscalRequests.Where(r => r.OperationId == operationId && r.CompletedAt == null)
            .ExecuteUpdateAsync(
                r => r.SetProperty(x => x.HttpStatus, (short?)status)
                    .SetProperty(x => x.ResponseBody, body)
                    .SetProperty(x => x.CompletedAt, (DateTimeOffset?)now),
                cancellationToken);

        if (completed == 0)
        {
            logger.LogWarning("FiscalResultIgnored {OperationId} {Mode}: the receipt is not pending any more", operationId, ModeName(request.Mode));
            return FiscalResultOutcome.Stored;
        }

        if (earlierPending)
        {
            // Stored all the same: the cloud cashbox has signed it, and not recording a signed receipt would lose it. Only a caller that ignores `next` gets here.
            logger.LogError("FiscalResultOutOfOrder {OperationId} {QueueId} {Number}", operationId, receipt.QueueId, receipt.Number);
        }

        if (state is null)
        {
            logger.LogError("FiscalStateMissing {RegisterId}", registerId);
        }
        else
        {
            state.PendingCount = Math.Max(0, state.PendingCount - 1);
            state.LastState = response.State;
            if (response.CertificateSerial is { } serial && receipt.Kind == TransactionKind.Start)
            {
                state.CertificateSerial = serial.Length > 100 ? serial[..100] : serial;
            }

            await db.SaveChangesAsync(cancellationToken);
            await AfterCompletedAsync(receipt, response, state, ledger, work, cancellationToken);
        }

        logger.LogInformation("FiscalResult {OperationId} {Mode} {Outcome} {HttpStatus} {Status}", operationId, ModeName(request.Mode), "completed", status, response.Status);
        return FiscalResultOutcome.Stored;
    }

    /// <summary>Closes the request with the cloud cashbox's answer and leaves the receipt pending (a lookup that found nothing, a fresh signature that arrived after the outage mark).</summary>
    private async Task<FiscalResultOutcome> CloseWithoutSigningAsync(FiscalRequest request, int status, string body, string outcome, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await db.FiscalRequests.Where(r => r.OperationId == request.OperationId && r.CompletedAt == null)
            .ExecuteUpdateAsync(
                r => r.SetProperty(x => x.HttpStatus, (short?)status)
                    .SetProperty(x => x.ResponseBody, body)
                    .SetProperty(x => x.CompletedAt, (DateTimeOffset?)now),
                cancellationToken);
        logger.LogInformation("FiscalResult {OperationId} {Mode} {Outcome} {HttpStatus}", request.OperationId, ModeName(request.Mode), outcome, status);
        return FiscalResultOutcome.Stored;
    }

    /// <summary>
    /// Runs inside the result's transaction, under the <c>RegisterFiscalStates</c> lock (and, for an outage row, the register's), after a receipt was completed and <c>PendingCount</c> saved:
    /// <list type="number">
    /// <item>a device failure opens or joins an outage (the kind of an open outage stays; <c>Cause</c> gets <c>scuFailed</c>);</item>
    /// <item>a null receipt signed without the failure bit ends the open outage, unless outage rows are still pending (they will be signed late first);</item>
    /// <item>an outage row that was the last pending one of an "unreachable" outage makes the closing null receipt (<see cref="RecordClosingNullReceiptAsync"/>).</item>
    /// </list>
    /// </summary>
    private async Task AfterCompletedAsync(
        ReceiptInfo receipt,
        FiscalResponse response,
        RegisterFiscalState state,
        LockedRegister? ledger,
        ResultWork work,
        CancellationToken cancellationToken)
    {
        if (response.Status == FiscalReceiptStatus.DeviceFailed)
        {
            work.Add(await outages.OpenOrJoinAsync(
                state,
                receipt.TransactionId,
                FiscalOutageKind.DeviceFailed,
                OutageService.CauseScuFailed,
                counts: receipt.Kind != TransactionKind.Null,
                receipt.RecordedAt,
                cancellationToken));
        }
        else if (receipt.Kind == TransactionKind.Null && state.OpenOutageId is { } open && !await HasPendingOutageRowsAsync(receipt.RegisterId, cancellationToken))
        {
            work.Add(await outages.EndAsync(state, open, receipt.TransactionId, cancellationToken));
        }

        if (receipt.OutageReceiptAt is not null)
        {
            await RecordClosingNullReceiptAsync(receipt, state, ledger, work, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private Task<bool> HasPendingOutageRowsAsync(Guid registerId, CancellationToken cancellationToken) =>
        db.FiscalReceipts.AsNoTracking().AnyAsync(f => f.RegisterId == registerId && f.Status == FiscalReceiptStatus.Pending && f.OutageReceiptAt != null, cancellationToken);

    /// <summary>
    /// The closing null receipt of an "unreachable" outage (spec FR-019, research R6): created when the last outage row was signed, in this transaction, with the next number, the automatic print row
    /// and <c>OutageId</c> set, and only when the outage has no unsigned closing null receipt already; its result ends the outage. The doorbell and the print signal are rung after the commit. It needs
    /// the register and its state, which an outage row's result locked up front (lock order). A register that is not in operation (stopped) records none.
    /// </summary>
    private async Task RecordClosingNullReceiptAsync(ReceiptInfo receipt, RegisterFiscalState state, LockedRegister? ledger, ResultWork work, CancellationToken cancellationToken)
    {
        if (state.OpenOutageId is not { } outageId || await HasPendingOutageRowsAsync(receipt.RegisterId, cancellationToken))
        {
            return;
        }

        var kind = await db.FiscalOutages.AsNoTracking().Where(o => o.Id == outageId).Select(o => o.Kind).SingleAsync(cancellationToken);
        if (kind != FiscalOutageKind.MiddlewareUnreachable || state.Status != RegisterFiscalStatus.InOperation)
        {
            return;
        }

        var unsignedClosing = await (
            from t in db.RegisterTransactions.AsNoTracking()
            join f in db.FiscalReceipts.AsNoTracking() on t.Id equals f.TransactionId
            where f.RegisterId == receipt.RegisterId && t.Kind == TransactionKind.Null && f.Status == FiscalReceiptStatus.Pending && f.OutageId == outageId
            select t.Id).AnyAsync(cancellationToken);
        if (unsignedClosing)
        {
            return;
        }

        if (ledger is null)
        {
            logger.LogError("FiscalClosingNullReceiptSkipped {RegisterId} {OutageId}: the register is missing", receipt.RegisterId, outageId);
            return;
        }

        var now = time.GetUtcNow();
        var booking = RegisterLedger.BookSpecial(ledger.State);
        var closing = new RegisterTransaction
        {
            Id = Guid.CreateVersion7(),
            RegisterId = receipt.RegisterId,
            Number = booking.Number,
            Kind = TransactionKind.Null,
            DayId = null,
            RecordedAt = now,
            RecordedById = Guid.Empty,
            RecordedByName = "System",
            Amount = 0m,
            BalanceAfter = booking.BalanceAfter,
        };
        var recorded = await FiscalGate.RecordAsync(db, new GateEntry(state, CanSign: true, Refuse: false, Bypassed: null), ledger.Register, closing, [], autoPrint: true, logger, cancellationToken);
        if (recorded.Notice is null)
        {
            logger.LogError("FiscalClosingNullReceiptSkipped {RegisterId} {OutageId}: it cannot be signed", receipt.RegisterId, outageId);
            return;
        }

        db.RegisterTransactions.Add(closing);
        db.ChangeTracker.Entries<FiscalReceipt>().Single(e => e.Entity.TransactionId == closing.Id).Entity.OutageId = outageId;
        work.Notice = recorded.Notice;
        logger.LogInformation("FiscalClosingNullReceipt {RegisterId} {OutageId} {TransactionId}", receipt.RegisterId, outageId, closing.Id);
    }

    private async Task RecordAnswerAsync(Guid operationId, int status, string? body, CancellationToken cancellationToken) =>
        await db.FiscalRequests.Where(r => r.OperationId == operationId && r.CompletedAt == null)
            .ExecuteUpdateAsync(r => r.SetProperty(x => x.HttpStatus, (short?)status).SetProperty(x => x.ResponseBody, body), cancellationToken);

    /// <summary>A response whose fields do not fit the columns is refused like any invalid response, instead of failing the transaction.</summary>
    private static void EnsureFits(FiscalResponse response)
    {
        if (response.ReceiptIdentification.Length > FiscalReceipt.IdentificationMaxLength
            || response.CashBoxIdentification.Length > Registers.Register.CashBoxIdentificationMaxLength
            || response.QrData is { Length: > 1000 }
            || response.QrCaption is { Length: > 100 })
        {
            throw new FiscalResponseException("invalidResponse", "A field of the response is longer than KILIAN stores.");
        }
    }

    private static byte[] Hash(string text) => SHA256.HashData(Encoding.UTF8.GetBytes(text));

    private static string ModeName(FiscalRequestMode mode) => mode switch
    {
        FiscalRequestMode.Lookup => "lookup",
        FiscalRequestMode.Late => "late",
        _ => "normal",
    };
}
