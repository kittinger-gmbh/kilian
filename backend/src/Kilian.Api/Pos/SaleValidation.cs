using System.Globalization;
using Kilian.Api.Articles;
using Kilian.Api.Auth;
using Kilian.Api.Customers;
using Kilian.Api.Data;
using Kilian.Api.Fiscal;
using Kilian.Api.Hosting;
using Kilian.Api.MovementReasons;
using Kilian.Api.Stock;
using Kilian.Api.StockLocations;
using Kilian.Api.SumUp;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

internal static partial class SaleRecorder
{
    /// <summary>
    /// The validation of <c>given</c> against the discounted total (data-model "Validation codes": <c>belowTotal</c>, <c>notAllowed</c>). The
    /// discount itself is checked by <see cref="SaleDocument.Validate"/> (T119). Pure; call it with a request that passed that validation.
    /// Empty when there is no discount or no given amount.
    /// </summary>
    public static IReadOnlyDictionary<string, string[]> ValidateDiscount(SaleInput input)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (input.Discount is not { } discount || input.Lines is not { Count: > 0 } lines)
        {
            return errors;
        }

        var subtotal = lines.Sum(SaleDocument.LineTotalOf);
        if (input.Given is { } given)
        {
            var total = subtotal - DiscountAmount(discount, subtotal);
            if (total <= 0m)
            {
                errors["given"] = ["notAllowed"];
            }
            else if (given < total)
            {
                errors["given"] = ["belowTotal"];
            }
        }

        return errors;
    }

    /// <summary>The total of a valid basket after the transaction discount: what <see cref="RecordAsync"/> stores as <c>Total</c>.</summary>
    public static decimal TotalOf(SaleInput input)
    {
        var subtotal = input.Lines!.Sum(SaleDocument.LineTotalOf);
        return subtotal - (input.Discount is { } discount ? DiscountAmount(discount, subtotal) : 0m);
    }

    /// <summary>
    /// The read-only half of <see cref="RecordAsync"/> (feature 013 start): the register exists and is active, the day rules allow a sale now
    /// (no day is created), every article exists and is active, and only commission articles are on more than one line. Takes no lock and writes nothing; the answer can be outdated a moment later,
    /// which is fine because the payment start repeats the register and day rules under the lock and the settled sale is never refused.
    /// </summary>
    public static async Task<SaleCheck> CheckAsync(
        Guid registerId,
        SaleInput input,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var register = await db.Registers.AsNoTracking().FirstOrDefaultAsync(r => r.Id == registerId, cancellationToken);
        var state = await db.RegisterStates.AsNoTracking().FirstOrDefaultAsync(r => r.RegisterId == registerId, cancellationToken);
        if (register is null || state is null)
        {
            return new SaleCheck(DomainRefusal.NotFound(), 0m, null);
        }

        if (!register.IsActive)
        {
            return new SaleCheck(await FiscalGate.InactiveRefusalAsync(db, registerId, cancellationToken), 0m, null);
        }

        // Feature 012 (research R22): the fiscal checks come before any amount goes to the terminal.
        if (await FiscalGate.CheckAsync(db, registerId, cancellationToken) is { } fiscalRefusal)
        {
            return new SaleCheck(fiscalRefusal, 0m, null);
        }

        DateOnly? openDate = null;
        if (state.OpenDayId is { } openId)
        {
            openDate = await db.RegisterDays.AsNoTracking().Where(d => d.Id == openId).Select(d => (DateOnly?)d.Date).FirstOrDefaultAsync(cancellationToken);
        }

        var today = clock.Today(time.GetUtcNow());
        var todayDay = await db.RegisterDays.AsNoTracking().Where(d => d.RegisterId == registerId && d.Date == today).FirstOrDefaultAsync(cancellationToken);
        var decision = DayRules.Decide(new DayState(openDate, todayDay?.Status), today);
        if (decision.Action == DayAction.Refuse)
        {
            return new SaleCheck(
                decision.Refusal == DayRefusal.DayNotClosed
                    ? PosRefusal.Refuse(PosRefusal.DayNotClosed, new Dictionary<string, object?> { ["date"] = decision.Date!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) })
                    : PosRefusal.Refuse(PosRefusal.DayClosed),
                0m,
                null);
        }

        var lines = input.Lines!;
        var articleIds = lines.Select(l => l.ArticleId).Distinct().ToList();
        var articles = await LoadArticleFactsAsync(db, articleIds, cancellationToken);
        var deleted = lines.FirstOrDefault(l => !articles.ContainsKey(l.ArticleId));
        if (deleted is not null)
        {
            return new SaleCheck(
                PosRefusal.Refuse(PosRefusal.ArticleDeleted, new Dictionary<string, object?> { ["article"] = new Dictionary<string, object?> { ["id"] = deleted.ArticleId } }),
                0m,
                null);
        }

        var inactive = lines.Select(l => articles[l.ArticleId]).FirstOrDefault(a => !a.IsActive);
        if (inactive is not null)
        {
            return new SaleCheck(
                PosRefusal.Refuse(
                    PosRefusal.ArticleInactive,
                    new Dictionary<string, object?> { ["article"] = new Dictionary<string, object?> { ["id"] = inactive.Id, ["name"] = inactive.Name } }),
                0m,
                null);
        }

        // The last moment to refuse: a card payment that SumUp settled is recorded as it is.
        if (HasRepeatedNormalArticle(lines, articles))
        {
            // Only the card payment start reads this answer, and it names the request's fields with the prefix of its sale.
            return new SaleCheck(DuplicateArticle("sale.lines"), 0m, null);
        }

        // Feature 017, until phase 10: a line without a tax rate cannot be signed, so nothing may be sent to the terminal for it.
        if (articles.Values.FirstOrDefault(a => a.TaxRateId is null) is { } unsignable)
        {
            throw FiscalGate.CannotSignWithoutTaxRate($"Card payment with article {unsignable.Id}");
        }

        if (input.Customer is { } customer)
        {
            // Read only (feature 015, FR-028): the start of a card payment refuses a customer that cannot be linked; the settled sale is never refused.
            var status = await db.Customers.AsNoTracking().Where(c => c.Id == customer.Id).Select(c => (CustomerStatus?)c.Status).FirstOrDefaultAsync(cancellationToken);
            if (status is null)
            {
                return new SaleCheck(PosRefusal.Refuse(PosRefusal.CustomerNotFound), 0m, null);
            }

            if (status != CustomerStatus.Active)
            {
                return new SaleCheck(PosRefusal.Refuse(PosRefusal.CustomerInactive), 0m, null);
            }
        }

        return new SaleCheck(null, TotalOf(input), decision.Action == DayAction.UseDay ? todayDay!.Id : null);
    }

    /// <summary>The discount in euros of a valid discount input for the subtotal.</summary>
    private static decimal DiscountAmount(DiscountInput discount, decimal subtotal) =>
        discount.Kind == "percent" ? PosMath.PercentDiscount(subtotal, discount.Value!.Value) : discount.Value!.Value;
}
