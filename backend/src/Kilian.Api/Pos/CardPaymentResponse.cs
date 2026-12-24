using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kilian.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

/// <summary>The body of <c>POST /api/pos/registers/{id}/card-payment</c> (contract <c>CardPaymentStart</c>); read by hand, so members are nullable.</summary>
/// <param name="Sale">The sale as <c>recordSale</c>; its payment method and given amount are ignored.</param>
/// <param name="CashPart">The part paid in cash, at least 0 and below the total, two decimals.</param>
/// <param name="Given">The amount handed over for the cash part; at least the cash part.</param>
public sealed record CardPaymentStart(SaleInput? Sale, decimal? CashPart, decimal? Given);

/// <summary>The terminal of a card payment as shown inside it; <see cref="Id"/> is <c>null</c> once the terminal was deleted.</summary>
public sealed record CardPaymentTerminalRef(Guid? Id, string Name);

/// <summary>The <c>CardPayment</c> schema of the contract: a card payment with its progress and, for the screen, the sale behind it.</summary>
public sealed record CardPaymentResponse(
    Guid Id,
    Guid SaleId,
    string Status,
    bool Active,
    string? Progress,
    decimal Total,
    decimal CashPart,
    decimal? Given,
    decimal? Change,
    decimal Amount,
    CardPaymentTerminalRef Terminal,
    DateTimeOffset StartedAt,
    DateTimeOffset Deadline,
    bool AbortRequested,
    string? FailureCode,
    object? Sale,
    bool Resolvable,
    Guid? TransactionId,
    Receipts.ReceiptPrintRef? ReceiptPrint)
{
    /// <summary>How long a payment stays <c>unclear</c> before an Admin may resolve it.</summary>
    public static readonly TimeSpan ResolvableAfter = TimeSpan.FromMinutes(5);

    /// <summary>The contract's name of a status (<c>timingOut</c>, <c>resolvedFailed</c>, ...).</summary>
    public static string StatusName(CardPaymentStatus status) => JsonNamingPolicy.CamelCase.ConvertName(status.ToString());

    /// <summary>The contract's name of a reader progress (<c>waitingForCard</c>, ...).</summary>
    public static string ProgressName(CardPaymentProgress progress) => JsonNamingPolicy.CamelCase.ConvertName(progress.ToString());

    /// <summary>
    /// Builds the response of <paramref name="payment"/>: with <c>succeeded</c> the recorded sale, otherwise the stored request so the screen
    /// can restore the basket.
    /// </summary>
    public static async Task<CardPaymentResponse> BuildAsync(KilianDbContext db, CardPayment payment, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var stored = CardPaymentRequest.Read(payment.SaleRequest);
        object? sale = null;
        RegisterTransactionDetails? recorded = null;
        if (payment.Status == CardPaymentStatus.Succeeded)
        {
            // Feature 012 (research R22, R23): once succeeded, the id of the recorded sale and its automatic print (null for a sale settled from unclear, FR-038).
            recorded = await RegisterTransactionDetails.LoadAsync(db, payment.RegisterId, payment.SaleId, cancellationToken);
            sale = recorded;
        }

        sale ??= stored.Sale with { PaymentMethod = "cash", Given = null };
        return new CardPaymentResponse(
            payment.Id,
            payment.SaleId,
            StatusName(payment.Status),
            CardPaymentStateMachine.IsActive(payment.Status),
            payment.Progress is { } progress ? ProgressName(progress) : null,
            payment.Total,
            payment.CashPart,
            stored.Given,
            stored.Given is { } given ? given - payment.CashPart : null,
            payment.Amount,
            new CardPaymentTerminalRef(payment.TerminalId, payment.TerminalName),
            payment.StartedAt,
            payment.Deadline,
            payment.AbortRequestedAt is not null,
            payment.FailureCode,
            sale,
            payment.Status == CardPaymentStatus.Unclear && now - payment.StartedAt >= ResolvableAfter,
            recorded?.Id,
            recorded?.ReceiptPrint);
    }
}

/// <summary>The sale request kept with a card payment (<c>CardPayments.SaleRequest</c>, at most 64 KB): the validated sale, the cash part and what was handed over.</summary>
internal sealed record CardPaymentRequest(SaleInput Sale, decimal CashPart, decimal? Given)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    public static CardPaymentRequest Read(string json) => JsonSerializer.Deserialize<CardPaymentRequest>(json, Options)!;
}

/// <summary>The computed ETag of a card payment (research R9): from <c>Id</c>, <c>Status</c> and <c>AbortRequestedAt</c>, not from the polling fields.</summary>
public static class CardPaymentEtag
{
    /// <summary>
    /// The refusal for a request whose <c>If-Match</c> is missing or <c>*</c> (428) or does not name the payment's current ETag (412);
    /// <c>null</c> when the request may proceed. A comma-separated list matches when it holds the current ETag; weak or strong spelling both count.
    /// </summary>
    public static IResult? Check(HttpRequest request, CardPayment payment)
    {
        var header = request.Headers.IfMatch.ToString();
        if (string.IsNullOrWhiteSpace(header) || header.Trim() == "*")
        {
            return Results.Problem(statusCode: StatusCodes.Status428PreconditionRequired);
        }

        var current = Of(payment)[2..];
        foreach (var token in header.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if ((token.StartsWith("W/", StringComparison.Ordinal) ? token[2..] : token) == current)
            {
                return null;
            }
        }

        return Hosting.Preconditions.PreconditionFailed();
    }

    /// <summary>The weak ETag <c>W/"…"</c> of the payment.</summary>
    public static string Of(CardPayment payment)
    {
        var text = $"{payment.Id:N}|{(byte)payment.Status}|{payment.AbortRequestedAt?.UtcTicks}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return "W/\"" + Convert.ToHexString(hash, 0, 8) + "\"";
    }
}
