using Kilian.Api.Data;
using Kilian.Api.SumUp;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

/// <summary>
/// The SumUp half of cancelling a card sale (feature 013, research R7, contracts/sumup.md): asks SumUp for the full refund outside any database
/// transaction. A resumed refund looks the transaction up first (<c>REFUNDED</c> counts as done); a 409 "not refundable" is looked up as well.
/// A failure moves the <c>pending</c> row to <c>failed</c> with the code (status-guarded); success is recorded by the caller together with the
/// cancellation.
/// </summary>
internal static class CardRefundRunner
{
    private const string Refunded = "REFUNDED";

    /// <summary>Refunds; returns <c>null</c> when the card part is refunded at SumUp, otherwise the failure code (the row is then <c>failed</c>).</summary>
    public static async Task<string?> ExecuteAsync(
        PendingRefund refund,
        ISumUpClient sumUp,
        KilianDbContext db,
        TimeProvider time,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        if (refund.Resume && await IsRefundedAsync(refund, sumUp, cancellationToken))
        {
            CardPaymentLog.Refund(logger, refund.RefundId, "succeeded", "resumed");
            return null;
        }

        var result = await sumUp.RefundAsync(refund.SumUpTransactionId, cancellationToken);
        if (result.IsSuccess)
        {
            CardPaymentLog.Refund(logger, refund.RefundId, "succeeded", "none");
            return null;
        }

        var code = result.Failure!.Code switch
        {
            "refundNotAllowed" => "refundNotAllowed",
            "notRefundable" => "notRefundable",
            _ => "serviceUnavailable",
        };
        if (code == "notRefundable" && await IsRefundedAsync(refund, sumUp, cancellationToken))
        {
            CardPaymentLog.Refund(logger, refund.RefundId, "succeeded", "alreadyRefunded");
            return null;
        }

        var endedAt = time.GetUtcNow();
        await db.CardRefunds.Where(r => r.Id == refund.RefundId && r.Status == CardRefundStatus.Pending).ExecuteUpdateAsync(
            set => set.SetProperty(r => r.Status, CardRefundStatus.Failed).SetProperty(r => r.FailureCode, code).SetProperty(r => r.EndedAt, endedAt),
            cancellationToken);
        CardPaymentLog.Refund(logger, refund.RefundId, "failed", code);
        return code;
    }

    private static async Task<bool> IsRefundedAsync(PendingRefund refund, ISumUpClient sumUp, CancellationToken cancellationToken)
    {
        if (refund.ClientTransactionId is not { Length: > 0 } clientTransactionId)
        {
            return false;
        }

        var found = await sumUp.FindTransactionAsync(clientTransactionId, cancellationToken);
        return found is { IsSuccess: true, Value: { } transaction }
            && string.Equals(transaction.Status, Refunded, StringComparison.OrdinalIgnoreCase);
    }
}
