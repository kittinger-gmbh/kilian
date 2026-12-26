using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.Pos;
using Kilian.Api.Receipts;
using Kilian.Api.Registers;
using Kilian.Api.TaxRates;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Fiscal;

/// <summary>
/// What <see cref="FiscalGate.EnterAsync"/> found under the <c>RegisterFiscalStates</c> lock: the tracked state row (<c>null</c> when the register has none), whether the
/// register can sign at all, whether the gate refuses what it finds (<see cref="Refuse"/>) and, when it does not, the code it would have refused with (<see cref="Bypassed"/>).
/// </summary>
internal sealed record GateEntry(RegisterFiscalState? State, bool CanSign, bool Refuse, string? Bypassed, FiscalNotice? Period = null);

/// <summary>The result of <see cref="FiscalGate.RecordAsync"/>: a refusal (nothing was added), or what to tell <see cref="FiscalNotifier"/> after the commit.</summary>
internal sealed record FiscalRecord(DomainRefusal? Refusal, FiscalNotice? Notice);

/// <summary>
/// The fiscal gate of every recorder (feature 012, T057; spec FR-010, FR-026, FR-037; research R22). A register records transactions only while it is in
/// operation: connected to its queue, start receipt created, not stopped, with a receipt printer. The gate has two halves:
/// <list type="bullet">
/// <item><see cref="CheckAsync"/> is read-only (no lock, no write): the check before a card amount is sent to the terminal, and the first look of every recorder's refusal.</item>
/// <item><see cref="EnterAsync"/> and <see cref="RecordAsync"/> run inside the recorder's locked transaction, in the lock order <c>Registers → RegisterStates → RegisterFiscalStates →
/// CardPayments → articles → StockLocations → FiscalOutages</c>: the first locks the register's fiscal state and decides, the second inserts the <c>FiscalReceipts</c> row
/// (<c>Pending</c>), its frozen <c>Normal</c> <c>FiscalRequests</c> row and the automatic <c>ReceiptPrints</c> row, and counts the pending receipt.</item>
/// </list>
/// A card sale that SumUp has already charged is recorded whatever the gate says (<c>refuse: false</c>, 013 FR-025): the code is logged as
/// <c>FiscalGate bypassed {RegisterId} {Code}</c>, and the sale is signed when the register can sign at all. Nothing here calls out of the process.
/// <para>
/// Feature 017, until its phase 10: the receipt and the signature of a line without a tax rate (Verrechnungskonto) do not exist yet. Such a
/// transaction is never signed or printed. It fails loudly before anything is stored, charged or paid back
/// (<see cref="CannotSignWithoutTaxRate"/>); only a card payment that is settled already is recorded, unsigned and logged as an error.
/// </para>
/// </summary>
internal static class FiscalGate
{
    /// <summary>
    /// The code a register in the given state is refused with, or <c>null</c> when it may record: <c>notFiscalized</c> (no queue connected),
    /// <c>startReceiptMissing</c> (connected, no start receipt), <c>registerStopped</c>, <c>noReceiptPrinter</c>.
    /// </summary>
    public static string? CodeFor(RegisterFiscalStatus? status, Guid? queueId, Guid? receiptPrinterId) =>
        status switch
        {
            null or RegisterFiscalStatus.NotFiscalized => PosRefusal.NotFiscalized,
            RegisterFiscalStatus.Connected => PosRefusal.StartReceiptMissing,
            RegisterFiscalStatus.Stopped => PosRefusal.RegisterStopped,
            _ when queueId is null => PosRefusal.NotFiscalized,
            _ when receiptPrinterId is null => PosRefusal.NoReceiptPrinter,
            _ => null,
        };

    /// <summary>
    /// The refusal for an inactive register: <c>registerStopped</c> after the stop receipt (which deactivates the register, spec FR-004, T102), else <c>registerInactive</c>.
    /// </summary>
    public static async Task<DomainRefusal> InactiveRefusalAsync(KilianDbContext db, Guid registerId, CancellationToken cancellationToken) =>
        await db.RegisterFiscalStates.AsNoTracking().AnyAsync(s => s.RegisterId == registerId && s.Status == RegisterFiscalStatus.Stopped, cancellationToken)
            ? PosRefusal.Refuse(PosRefusal.RegisterStopped)
            : PosRefusal.Refuse(PosRefusal.RegisterInactive);

    /// <summary>The loud failure for a line without a tax rate (feature 017, until phase 10): better no sale than a wrong signature.</summary>
    public static InvalidOperationException CannotSignWithoutTaxRate(string what) =>
        new($"{what}: a line without a tax rate cannot be signed yet (Verrechnungskonto).");

    /// <summary>
    /// The read-only check (no lock, no write): <c>null</c> when the register may record now, else the 409 refusal. A register that does not exist is not this check's
    /// business (the caller answers 404 itself).
    /// </summary>
    public static async Task<DomainRefusal?> CheckAsync(KilianDbContext db, Guid registerId, CancellationToken cancellationToken)
    {
        var register = await db.Registers.AsNoTracking().Where(r => r.Id == registerId)
            .Select(r => new { r.FiscalQueueId, r.ReceiptPrinterId }).FirstOrDefaultAsync(cancellationToken);
        if (register is null)
        {
            return null;
        }

        var status = await db.RegisterFiscalStates.AsNoTracking().Where(s => s.RegisterId == registerId)
            .Select(s => (RegisterFiscalStatus?)s.Status).FirstOrDefaultAsync(cancellationToken);
        return CodeFor(status, register.FiscalQueueId, register.ReceiptPrinterId) is { } code ? PosRefusal.Refuse(code) : null;
    }

    /// <summary>
    /// Locks the register's <c>RegisterFiscalStates</c> row (after the register and its state, before any card payment, article or location) and decides. With
    /// <paramref name="refuse"/> a code is a refusal; without it the code is remembered for the log line of <see cref="RecordAsync"/> and the transaction goes on.
    /// </summary>
    public static async Task<(GateEntry Entry, DomainRefusal? Refusal)> EnterAsync(
        KilianDbContext db,
        Register register,
        RegisterState registerState,
        DateTimeOffset now,
        ShopClock clock,
        bool refuse,
        CancellationToken cancellationToken)
    {
        var state = await db.LockAsync<RegisterFiscalState>(register.Id, cancellationToken);
        var code = CodeFor(state?.Status, register.FiscalQueueId, register.ReceiptPrinterId);
        if (code is not null && refuse)
        {
            return (new GateEntry(state, false, true, null), PosRefusal.Refuse(code));
        }

        // A register that is not in operation has no signed start receipt in front of this receipt: it can only be signed when it is (card sale bypass).
        var canSign = state is { Status: RegisterFiscalStatus.InOperation } && register.FiscalQueueId is not null;

        // Due monthly and yearly receipts come first, in the same locked transaction (research R7, spec FR-037); also for a card sale that is settled whatever the gate says.
        var period = canSign ? await PeriodReceipts.RecordInTransactionAsync(db, clock, register, registerState, state, now, closingDay: false, cancellationToken) : null;
        return (new GateEntry(state, canSign, refuse, code, period), null);
    }

    /// <summary>
    /// Inserts what a recorded transaction needs for signing and printing (call inside the recorder's transaction, after the transaction row and its lines are
    /// added to the context, before <c>SaveChanges</c>): the <c>Pending</c> <see cref="FiscalReceipt"/> with the register name and the current company profile version as
    /// snapshots, the <see cref="FiscalRequest"/> with the frozen body of <see cref="FiscalRequestBuilder"/>, the automatic <see cref="ReceiptPrint"/> row (<paramref name="autoPrint"/>
    /// and a receipt printer, not for deposits and withdrawals, research R25), and raises <c>PendingCount</c>. Returns a refusal in <see cref="GateEntry.Refuse"/> mode when
    /// a tax rate has no RKSV category or there is no company data.
    /// </summary>
    public static async Task<FiscalRecord> RecordAsync(
        KilianDbContext db,
        GateEntry entry,
        Register register,
        RegisterTransaction transaction,
        IReadOnlyList<RegisterSaleLine> lines,
        bool autoPrint,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        if (entry.Bypassed is { } bypassed)
        {
            PosLog.FiscalBypassed(logger, register.Id, bypassed);
        }

        if (!entry.CanSign || entry.State is null || register.FiscalQueueId is not { } queueId)
        {
            return new FiscalRecord(null, null);
        }

        if (lines.Any(line => line.TaxRateId is null))
        {
            if (entry.Refuse)
            {
                throw CannotSignWithoutTaxRate($"Transaction {transaction.Id}");
            }

            logger.LogError("FiscalGate {RegisterId} cannot sign {TransactionId}: a line without a tax rate", register.Id, transaction.Id);
            return new FiscalRecord(null, entry.Period);
        }

        var versionId = await CurrentProfileVersionAsync(db, cancellationToken);
        if (versionId is null)
        {
            if (entry.Refuse)
            {
                return new FiscalRecord(PosRefusal.Refuse(PosRefusal.CompanyProfileIncomplete), null);
            }

            logger.LogError("FiscalGate {RegisterId} cannot sign {TransactionId}: no company data", register.Id, transaction.Id);
            return new FiscalRecord(null, null);
        }

        var (requestLines, missing) = await LinesAsync(db, lines, cancellationToken);
        if (missing.Count > 0 && entry.Refuse)
        {
            return new FiscalRecord(PosRefusal.Refuse(PosRefusal.MissingRksvCategory, new Dictionary<string, object?> { ["names"] = missing }), null);
        }

        var body = FiscalRequestBuilder.Build(new FiscalRequestInput(
            queueId,
            register.Id,
            transaction.Id,
            transaction.RecordedAt,
            transaction.Kind,
            transaction.PaymentMethod,
            transaction.Amount,
            transaction.Given,
            transaction.Change,
            transaction.CardAmount,
            requestLines,
            transaction.CancelsTransactionId,
            FiscalRequestMode.Normal));

        db.FiscalReceipts.Add(new FiscalReceipt
        {
            TransactionId = transaction.Id,
            RegisterId = register.Id,
            QueueId = queueId,
            Number = transaction.Number,
            ReceiptCase = FiscalRequestBuilder.ReceiptCaseOf(transaction.Kind, FiscalRequestMode.Normal),
            RegisterName = register.Name,
            CompanyProfileVersionId = versionId.Value,
            Status = FiscalReceiptStatus.Pending,
        });
        db.FiscalRequests.Add(new FiscalRequest
        {
            OperationId = transaction.Id,
            TransactionId = transaction.Id,
            Mode = FiscalRequestMode.Normal,
            Body = body,
            BodyHash = SHA256.HashData(Encoding.UTF8.GetBytes(body)),
            CreatedAt = transaction.RecordedAt,
        });

        Guid? printId = null;
        if (autoPrint && transaction.Kind is not (TransactionKind.Deposit or TransactionKind.Withdrawal) && register.ReceiptPrinterId is { } printerId
            && await db.Printers.AsNoTracking().Where(p => p.Id == printerId).Select(p => p.Name).FirstOrDefaultAsync(cancellationToken) is { } printerName)
        {
            printId = Guid.CreateVersion7();
            db.ReceiptPrints.Add(new ReceiptPrint
            {
                Id = printId.Value,
                TransactionId = transaction.Id,
                Variant = ReceiptPrintVariant.Original,
                PrinterId = printerId,
                PrinterName = printerName.Length > ReceiptPrint.PrinterNameMaxLength ? printerName[..ReceiptPrint.PrinterNameMaxLength] : printerName,
                Automatic = true,
                RequestedAt = transaction.RecordedAt,
                RequestedById = Guid.Empty,
                RequestedByName = "System",
                Outcome = ReceiptPrintOutcome.Queued,
            });
        }

        entry.State.PendingCount++;
        return new FiscalRecord(null, new FiscalNotice(queueId, printId, entry.Period?.ExtraPrintIds));
    }

    /// <summary>The id of the company profile version a receipt snapshots: the current one, or the newest version when the profile row is missing; <c>null</c> without any.</summary>
    internal static async Task<Guid?> CurrentProfileVersionAsync(KilianDbContext db, CancellationToken cancellationToken) =>
        await db.CompanyProfile.AsNoTracking().Select(p => (Guid?)p.CurrentVersionId).FirstOrDefaultAsync(cancellationToken)
        ?? await db.CompanyProfileVersions.AsNoTracking().OrderByDescending(v => v.CreatedAt).Select(v => (Guid?)v.Id).FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// The request lines of a sale or cancellation with the RKSV category of each tax rate. A tax rate without a category is reported in <c>Missing</c> (as "20 %") and
    /// mapped by its percentage (20 normal, 10 reduced 1, 13 reduced 2, 0 zero, else special) for a recording that must not be refused.
    /// </summary>
    private static async Task<(List<FiscalRequestLine> Lines, List<string> Missing)> LinesAsync(
        KilianDbContext db,
        IReadOnlyList<RegisterSaleLine> lines,
        CancellationToken cancellationToken)
    {
        var requestLines = new List<FiscalRequestLine>();
        var missing = new List<string>();
        if (lines.Count == 0)
        {
            return (requestLines, missing);
        }

        var ids = lines.Select(l => l.RequireTaxRate().Id).Distinct().ToList();
        var categories = await db.TaxRates.AsNoTracking().Where(r => ids.Contains(r.Id)).Select(r => new { r.Id, r.RksvCategory }).ToDictionaryAsync(r => r.Id, r => r.RksvCategory, cancellationToken);
        foreach (var line in lines.OrderBy(l => l.Position))
        {
            var (rateId, rate) = line.RequireTaxRate();
            var stored = categories.GetValueOrDefault(rateId);
            if (stored is null)
            {
                var name = PercentName(rate);
                if (!missing.Contains(name))
                {
                    missing.Add(name);
                }
            }

            requestLines.Add(new FiscalRequestLine(
                line.ArticleName,
                line.Ean?.Trim() is { Length: > 0 } ean ? ean : line.ArticleId.ToString("D", CultureInfo.InvariantCulture),
                line.Count,
                line.LineTotal,
                rate,
                stored ?? CategoryByPercentage(rate)));
        }

        return (requestLines, missing);
    }

    /// <summary>The tax rate as the Admin sees it: <c>20 %</c>, <c>7,5 %</c>.</summary>
    internal static string PercentName(decimal percentage) =>
        percentage.ToString("0.##", CultureInfo.GetCultureInfo("de-AT")) + " %";

    private static RksvCategory CategoryByPercentage(decimal percentage) => percentage switch
    {
        20m => RksvCategory.Normal,
        10m => RksvCategory.Reduced1,
        13m => RksvCategory.Reduced2,
        0m => RksvCategory.Zero,
        _ => RksvCategory.Special,
    };
}
