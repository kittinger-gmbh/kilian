using System.Linq.Expressions;
using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.DiscountLevels;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Labels;
using Kilian.Api.Pos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kilian.Api.Customers;

/// <summary>The read models of customers: the list with its filter and sort, the duplicate check, the details with revenue and the sales of a customer.</summary>
internal static class CustomerQueries
{
    /// <summary>The sales and cancellations of one page (FR-034).</summary>
    private const int CustomerSalesPageSize = 50;

    internal static async Task<DiscountLevel?> ReadLevel(KilianDbContext db, Guid? levelId, CancellationToken cancellationToken) =>
        levelId is { } id ? await db.DiscountLevels.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, cancellationToken) : null;

    /// <summary>The details of one customer: revenue (FR-035), sale counts and the created and last-changed stamps.</summary>
    internal static async Task<CustomerDetails> ViewOf(KilianDbContext db, Customer customer, DiscountLevel? level, bool showActor, CancellationToken cancellationToken)
    {
        // Cancellation totals are stored negative, so the revenue is the plain sum; a sale is cancelled at most once.
        var totals = await db.RegisterTransactions.AsNoTracking()
            .Where(t => t.CustomerId == customer.Id && (t.Kind == TransactionKind.Sale || t.Kind == TransactionKind.Cancellation))
            .GroupBy(t => t.Kind)
            .Select(g => new { Kind = g.Key, Count = g.Count(), Total = g.Sum(t => t.Total ?? 0m) })
            .ToListAsync(cancellationToken);
        var sales = totals.FirstOrDefault(t => t.Kind == TransactionKind.Sale);
        var cancellations = totals.FirstOrDefault(t => t.Kind == TransactionKind.Cancellation);
        // The retention date (FR-046a) is for the holders of customers.manage only, the same check that shows the actor. An anonymised
        // customer has no retention left to show.
        var retentionDueOn = showActor && customer.Status != CustomerStatus.Anonymised
            ? CustomerRetention.DueOn(customer.LastSaleAt, customer.CreatedAt)
            : (DateOnly?)null;
        var (created, changed) = await HistoryEndpoints.ReadStamps(db, HistoryEntityType.Customer, customer.Id, showActor, cancellationToken);
        return CustomerDetails.From(
            customer,
            level,
            totals.Sum(t => t.Total),
            (sales?.Count ?? 0) - (cancellations?.Count ?? 0),
            totals.Count > 0,
            retentionDueOn,
            created,
            changed);
    }

    /// <summary>
    /// The sales and cancellations linked to the customer, newest first, 50 per page (FR-034). A sale is flagged <c>cancelled</c> when a
    /// cancellation reverses it (the unique <c>CancelsTransactionId</c>). <c>null</c> when the customer does not exist.
    /// </summary>
    internal static async Task<CustomerSalesPage?> SalesPageAsync(KilianDbContext db, Guid id, int? page, CancellationToken cancellationToken)
    {
        if (!await db.Customers.AsNoTracking().AnyAsync(c => c.Id == id, cancellationToken))
        {
            return null;
        }

        var current = Math.Max(1, page ?? 1);
        var rows = db.RegisterTransactions.AsNoTracking()
            .Where(t => t.CustomerId == id && (t.Kind == TransactionKind.Sale || t.Kind == TransactionKind.Cancellation));
        var total = await rows.CountAsync(cancellationToken);
        var pageRows = await rows
            .OrderByDescending(t => t.RecordedAt)
            .ThenByDescending(t => t.Number)
            .Skip((current - 1) * CustomerSalesPageSize)
            .Take(CustomerSalesPageSize)
            .Select(t => new
            {
                t.Id,
                t.Kind,
                t.RecordedAt,
                t.RegisterId,
                RegisterName = db.Registers.Where(r => r.Id == t.RegisterId).Select(r => r.Name).FirstOrDefault() ?? "",
                t.Number,
                Total = t.Total ?? 0m,
                CustomerDiscount = t.CustomerDiscountAmount ?? 0m,
                Cancelled = db.RegisterTransactions.Any(c => c.CancelsTransactionId == t.Id),
            })
            .ToListAsync(cancellationToken);
        var items = pageRows
            .Select(r => new CustomerSale(
                r.Id,
                r.Kind == TransactionKind.Sale ? "sale" : "cancellation",
                r.RecordedAt,
                new CustomerSaleRegister(r.RegisterId, r.RegisterName),
                r.Number,
                r.Total,
                r.CustomerDiscount,
                r.Cancelled))
            .ToList();
        return new CustomerSalesPage(items, current, CustomerSalesPageSize, total);
    }

    /// <summary>The customers the list shows: active only, unless <c>includeInactive</c> (deactivated and anonymised customers too).</summary>
    internal static IQueryable<Customer> Shown(KilianDbContext db, CustomerQuery query) =>
        query.IncludeInactive
            ? db.Customers.AsNoTracking()
            : db.Customers.AsNoTracking().Where(c => c.Status == CustomerStatus.Active);

    /// <summary>
    /// The column filters as one AND-combined condition that translates to SQL. Substring matches use the database's case-insensitive
    /// collation (R8); spaces and hyphens are ignored in card numbers and phone numbers.
    /// </summary>
    internal static IQueryable<Customer> Filtered(IQueryable<Customer> customers, CustomerQuery query)
    {
        if (query.Name is { } name)
        {
            customers = customers.Where(c => c.FirstName!.Contains(name) || c.LastName!.Contains(name));
        }

        if (query.Address is { } address)
        {
            customers = customers.Where(c =>
                c.Street!.Contains(address) || c.HouseNumber!.Contains(address) || c.Plz!.Contains(address) || c.Place!.Contains(address));
        }

        if (query.Email is { } email)
        {
            customers = customers.Where(c => c.Email!.Contains(email));
        }

        if (query.Phone is { } phone)
        {
            var digits = phone.Replace(" ", "");
            customers = customers.Where(c => c.Phone!.Replace(" ", "").Contains(digits));
        }

        if (query.CardNumber is { } card && card.Replace(" ", "").Replace("-", "") is { Length: > 0 } cardDigits)
        {
            customers = customers.Where(c => c.CardEan!.Contains(cardDigits));
        }

        if (query.DiscountLevel is { } level)
        {
            if (level == CustomerQuery.NoDiscountLevel)
            {
                customers = customers.Where(c => c.DiscountLevelId == null);
            }
            else
            {
                var levelId = Guid.Parse(level);
                customers = customers.Where(c => c.DiscountLevelId == levelId);
            }
        }

        return customers;
    }

    /// <summary>
    /// The sort of the list. Every key is followed by the name (last, then first) and the id, all in the chosen direction, so that the
    /// order is total and paging is stable.
    /// </summary>
    internal static IOrderedQueryable<Customer> Sorted(IQueryable<Customer> customers, CustomerQuery query, KilianDbContext db)
    {
        var descending = query.Direction == "desc";
        return query.Sort switch
        {
            "address" => Ordered(customers, c => c.Street, descending)
                .AndThen(c => c.HouseNumber, descending)
                .AndThen(c => c.Plz, descending)
                .AndThen(c => c.Place, descending)
                .ByName(descending),
            "email" => Ordered(customers, c => c.Email, descending).ByName(descending),
            "phone" => Ordered(customers, c => c.Phone, descending).ByName(descending),
            "discountLevel" => Ordered(
                    customers,
                    c => db.DiscountLevels.Where(l => l.Id == c.DiscountLevelId).Select(l => l.Name).FirstOrDefault(),
                    descending)
                .ByName(descending),
            "cardNumber" => Ordered(customers, c => c.CardEan, descending).AndThen(c => c.Id, descending),
            _ => Ordered(customers, c => c.LastName, descending).ByName(descending),
        };
    }

    private static IOrderedQueryable<Customer> Ordered<TKey>(IQueryable<Customer> customers, Expression<Func<Customer, TKey>> key, bool descending) =>
        descending ? customers.OrderByDescending(key) : customers.OrderBy(key);

    private static IOrderedQueryable<Customer> AndThen<TKey>(this IOrderedQueryable<Customer> customers, Expression<Func<Customer, TKey>> key, bool descending) =>
        descending ? customers.ThenByDescending(key) : customers.ThenBy(key);

    /// <summary>The name and id tie-breakers of the list sort (last name, first name, id).</summary>
    private static IOrderedQueryable<Customer> ByName(this IOrderedQueryable<Customer> customers, bool descending) =>
        customers.AndThen(c => c.LastName, descending).AndThen(c => c.FirstName, descending).AndThen(c => c.Id, descending);

    /// <summary>Matches per kind of the duplicate warning (R10).</summary>
    private const int MaxDuplicates = 5;

    /// <summary>
    /// The customers with the same PLZ are loaded and compared with <see cref="DuplicateKeys"/> in memory (R10). Without a PLZ there is no
    /// check. The name key needs a first and a last name; the address key needs a street. The customer being edited is excluded.
    /// </summary>
    internal static async Task<DuplicateResult> Duplicates(KilianDbContext db, DuplicateQuery query, CancellationToken cancellationToken)
    {
        var empty = new DuplicateResult([], []);
        if (query.Plz is not { } plz)
        {
            return empty;
        }

        var place = query.Place ?? string.Empty;
        var nameKey = query.FirstName is { } first && query.LastName is { } last ? DuplicateKeys.NameKey(first, last, plz, place) : null;
        var addressKey = query.Street is { } street ? DuplicateKeys.AddressKey(street, query.HouseNumber ?? string.Empty, plz, place) : null;
        if (nameKey is null && addressKey is null)
        {
            return empty;
        }

        var neighbours = await db.Customers.AsNoTracking()
            .Where(c => c.Plz == plz)
            .OrderBy(c => c.LastName).ThenBy(c => c.FirstName).ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);
        var candidates = neighbours.Where(c => c.Id != (query.Id ?? Guid.Empty)).ToList();

        var byName = nameKey is null
            ? new List<DuplicateMatch>()
            : Matches(candidates, c => c.FirstName is { } f && c.LastName is { } l && DuplicateKeys.NameKey(f, l, c.Plz ?? string.Empty, c.Place ?? string.Empty) == nameKey);
        var byAddress = addressKey is null
            ? new List<DuplicateMatch>()
            : Matches(candidates, c => c.Street is { } s && DuplicateKeys.AddressKey(s, c.HouseNumber ?? string.Empty, c.Plz ?? string.Empty, c.Place ?? string.Empty) == addressKey);
        return new DuplicateResult(byName, byAddress);
    }

    private static List<DuplicateMatch> Matches(IEnumerable<Customer> candidates, Func<Customer, bool> match) =>
        candidates
            .Where(match)
            .Take(MaxDuplicates)
            .Select(c => new DuplicateMatch(c.Id, CustomerSummary.DisplayNameOf(c), c.Plz, c.Place, c.Street, c.HouseNumber))
            .ToList();
}
