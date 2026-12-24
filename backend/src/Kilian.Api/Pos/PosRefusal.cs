using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Kilian.Api.Pos;

/// <summary>
/// The 409 refusals of the point of sale (contract <c>PosRefusal</c>, data-model "Refusal codes"): a problem body whose <c>code</c> names
/// the reason and whose other members carry the details (<c>date</c>, <c>available</c>, <c>article</c>, ...). Same shape as the
/// <c>MovementRefusal</c> of feature 005.
/// </summary>
public static class PosRefusal
{
    /// <summary>The register is inactive.</summary>
    public const string RegisterInactive = "registerInactive";

    /// <summary>Today's day is closed.</summary>
    public const string DayClosed = "dayClosed";

    /// <summary>An earlier day is still open; <c>date</c> names it.</summary>
    public const string DayNotClosed = "dayNotClosed";

    /// <summary>A closing was requested without an open day.</summary>
    public const string NoOpenDay = "noOpenDay";

    /// <summary>An article of the basket is inactive; <c>article</c> names it.</summary>
    public const string ArticleInactive = "articleInactive";

    /// <summary>An article of the basket was deleted.</summary>
    public const string ArticleDeleted = "articleDeleted";

    /// <summary>The balance would fall below 0,00; <c>available</c> is the balance.</summary>
    public const string InsufficientCash = "insufficientCash";

    /// <summary>The sale was cancelled before; <c>cancellation</c> names the cancellation.</summary>
    public const string AlreadyCancelled = "alreadyCancelled";

    /// <summary>The transaction is a cancellation and cannot be cancelled.</summary>
    public const string IsCancellation = "isCancellation";

    /// <summary>The transaction is not a sale.</summary>
    public const string NotASale = "notASale";

    /// <summary>The stock location of the register is inactive (cancellation of an old sale); <c>location</c> names it.</summary>
    public const string LocationInactive = "locationInactive";

    /// <summary>The counted cash differs from the balance; <c>expected</c>, <c>counted</c>, <c>difference</c>.</summary>
    public const string CountMismatch = "countMismatch";

    /// <summary>A transaction was recorded since the closing screen was opened; <c>overview</c> holds the current figures.</summary>
    public const string LastNumberChanged = "lastNumberChanged";

    /// <summary>The day cannot be reopened (not today, not closed, or not the latest day).</summary>
    public const string NotReopenable = "notReopenable";

    /// <summary>The client id is used by a transaction of another register.</summary>
    public const string IdConflict = "idConflict";

    /// <summary>The register has no card terminal assigned (feature 013).</summary>
    public const string NoCardTerminal = "noCardTerminal";

    /// <summary>The assigned card terminal is deactivated.</summary>
    public const string TerminalInactive = "terminalInactive";

    /// <summary>The menu lock of the card terminal is not active.</summary>
    public const string MenuLockInactive = "menuLockInactive";

    /// <summary>SumUp reports the terminal offline.</summary>
    public const string TerminalOffline = "terminalOffline";

    /// <summary>Another card payment is active on the terminal, or SumUp reports it busy.</summary>
    public const string TerminalBusy = "terminalBusy";

    /// <summary>The register already has an active card payment (or an action is refused while one runs).</summary>
    public const string CardPaymentRunning = "cardPaymentRunning";

    /// <summary>The register has no active card payment to abort.</summary>
    public const string NoCardPayment = "noCardPayment";

    /// <summary>SumUp is not reachable (429, 5xx, timeout, network, unknown error).</summary>
    public const string ServiceUnavailable = "serviceUnavailable";

    /// <summary>SumUp refused the credentials or the setup (401, 403).</summary>
    public const string Configuration = "configuration";

    /// <summary>The device is processing; the payment can no longer be aborted.</summary>
    public const string AbortNotPossible = "abortNotPossible";

    /// <summary>The payment is not <c>unclear</c>, or not yet old enough to be resolved.</summary>
    public const string NotUnclear = "notUnclear";

    /// <summary>The linked customer does not exist (feature 015, FR-028).</summary>
    public const string CustomerNotFound = "customerNotFound";

    /// <summary>The linked customer is deactivated or anonymised (feature 015, FR-028).</summary>
    public const string CustomerInactive = "customerInactive";

    /// <summary>The card refund failed; <c>detail.code</c> is <c>refundNotAllowed</c>, <c>notRefundable</c> or <c>serviceUnavailable</c>.</summary>
    public const string CardRefundFailed = "cardRefundFailed";

    /// <summary>The register is not connected to a fiscal queue (feature 012, FR-010).</summary>
    public const string NotFiscalized = "notFiscalized";

    /// <summary>The register is connected, but its start receipt does not exist yet.</summary>
    public const string StartReceiptMissing = "startReceiptMissing";

    /// <summary>The register's stop receipt exists: every transaction is refused.</summary>
    public const string RegisterStopped = "registerStopped";

    /// <summary>The register has no receipt printer chosen (FR-026).</summary>
    public const string NoReceiptPrinter = "noReceiptPrinter";

    /// <summary>A tax rate of a sale line has no RKSV category; <c>names</c> lists the tax rates.</summary>
    public const string MissingRksvCategory = "missingRksvCategory";

    /// <summary>No company data exists to snapshot on the receipt.</summary>
    public const string CompanyProfileIncomplete = "companyProfileIncomplete";

    /// <summary>The refusal of a failed card refund, with the reason in <c>detail.code</c>.</summary>
    public static DomainRefusal CardRefundFailedRefusal(string reason) =>
        Refuse(CardRefundFailed, new Dictionary<string, object?> { ["detail"] = new Dictionary<string, object?> { ["code"] = reason } });

    /// <summary>The refusal of a failed card refund, with the reason in <c>detail.code</c>.</summary>
    public static IResult CardRefundFailedBecause(string reason) => CardRefundFailedRefusal(reason).ToResult();

    /// <summary>A 409 refusal with <paramref name="code"/> and optional members, as domain data.</summary>
    public static DomainRefusal Refuse(string code, IReadOnlyDictionary<string, object?>? members = null) => DomainRefusal.Conflict(code, members);

    /// <summary>A 409 refusal with <paramref name="code"/> and optional members.</summary>
    public static IResult Of(string code, IReadOnlyDictionary<string, object?>? members = null) => Refuse(code, members).ToResult();

    /// <summary>The code of a domain refusal, or <c>null</c> when it is not a 409 refusal.</summary>
    public static string? CodeOf(DomainRefusal refusal) => refusal.Kind == RefusalKind.Conflict ? refusal.Code : null;

    /// <summary>The code of a refusal result, or <c>null</c> when the result is not a 409 refusal of this kind.</summary>
    public static string? CodeOf(IResult result) =>
        result is ProblemHttpResult { ProblemDetails.Extensions: var extensions }
        && extensions.TryGetValue("code", out var code)
            ? code?.ToString()
            : null;
}
