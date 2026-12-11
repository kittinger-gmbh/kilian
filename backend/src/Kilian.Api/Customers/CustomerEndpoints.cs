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

namespace Kilian.Api.Customers;

/// <summary>
/// Customer endpoints (feature 015, US1; FR-005–FR-016, FR-042). Reads need <c>customers.view</c>, writes <c>customers.edit</c> (User and
/// Admin). Concurrency as the vendor endpoints: <c>If-Match</c> missing → 428, stale → 412 (with the current state). Personal data never
/// reaches a log line (FR-046): only ids and counts.
/// <para>
/// Lock order (research R6): register → register state → <b>discount level → customer</b> → articles → location. The level is locked before
/// the customer because <c>DELETE /api/discount-levels/{id}</c> locks the level and then reads the customers that use it.
/// </para>
/// </summary>
public static partial class CustomerEndpoints
{
    public const int MaxBodyBytes = JsonBody.MaxBytes;

    private const string ProblemJson = "application/problem+json";
    private const string LogCategory = "Kilian.Api.Customers";
    private const int MaxCardAttempts = 5;
    private const int CustomerSalesPageSize = 50;
    private const int MinCardLabels = 1;
    private const int MaxCardLabels = 50;

    public static IEndpointRouteBuilder MapCustomers(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/customers");

        // The body is read by hand (see POST /api/vendors): a typed body parameter would add a content-type route constraint.
        group.MapPost("/", CreateCustomer)
            .WithName("createCustomer")
            .WithSummary("Create a customer; without cardNumber one is generated (FR-011–FR-014)")
            .Produces<CustomerDetails>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(CustomerInput)))
            .RequireAuthorization(Permissions.CustomersEdit);

        group.MapGet("/{id:guid}", GetCustomer)
            .WithName("getCustomer")
            .WithSummary("Customer details with revenue (FR-033, FR-035)")
            .Produces<CustomerDetails>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.CustomersView);

        group.MapPut("/{id:guid}", UpdateCustomer)
            .WithName("updateCustomer")
            .WithSummary("Change the customer's data (not the card number); refused for deactivated and anonymised customers")
            .Produces<CustomerDetails>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(CustomerInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.CustomersEdit);

        MapEraseRoutes(group);

        group.MapGet("/{id:guid}/history", (Guid id, KilianDbContext db, CancellationToken cancellationToken) =>
                HistoryEndpoints.GetHistory(HistoryEntityType.Customer, id, db, cancellationToken))
            .WithName("getCustomerHistory")
            .WithSummary("All history entries of a customer, newest first (FR-009)")
            .Produces<HistoryEntryResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.CustomersView);

        group.MapGet("/{id:guid}/sales", GetCustomerSales)
            .WithName("listCustomerSales")
            .WithSummary("Sales and cancellations linked to the customer, newest first, 50 per page (FR-034)")
            .Produces<CustomerSalesPage>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.CustomersView)
            .RequireAuthorization(Permissions.RegistersView);

        // Feature 015, US6 (FR-047, FR-048): the card number as a price-free label, through the 006 job and printer rules.
        group.MapPost("/{id:guid}/card-labels", PrintCardLabels)
            .WithName("printCustomerCardLabels")
            .WithSummary("Print the card number as a price-free label on a label printer (FR-047, FR-048)")
            .Produces<LabelPrintResult>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(CustomerCardLabelRequest)))
            .RequireAuthorization(Permissions.CustomersEdit)
            .RequireAuthorization(Permissions.LabelsPrint);

        group.MapPost("/query", QueryCustomers)
            .WithName("queryCustomers")
            .WithSummary("One page of the customer list with the column filters and sort (FR-002–FR-004)")
            .Produces<CustomerPage>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(CustomerQuery)))
            .RequireAuthorization(Permissions.CustomersView);

        group.MapPost("/card-lookup", LookupCard)
            .WithName("lookupCustomerCard")
            .WithSummary("The customer of a scanned card number, for the till (FR-022, FR-023)")
            .Produces<TillCustomer>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(CardLookupInput)))
            .RequireAuthorization(Permissions.CustomersView)
            .RequireAuthorization(Permissions.PosSell);

        group.MapPost("/search", SearchCustomers)
            .WithName("searchCustomers")
            .WithSummary("Till search over all attributes of active customers, at most 20 (FR-024)")
            .Produces<TillCustomer[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(CustomerSearchInput)))
            .RequireAuthorization(Permissions.CustomersView)
            .RequireAuthorization(Permissions.PosSell);

        group.MapPost("/duplicates", FindDuplicates)
            .WithName("findCustomerDuplicates")
            .WithSummary("Possible duplicates by name and place, and by address (FR-008; research R10); never blocks")
            .Produces<DuplicateResult>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(DuplicateQuery)))
            .RequireAuthorization(Permissions.CustomersEdit);

        return endpoints;
    }

    /// <summary>The body of <c>lookupCustomerCard</c> (contract): the 13-digit card number, in the body and never in the URL.</summary>
    private sealed record CardLookupInput(string CardNumber);

    /// <summary>The body of <c>searchCustomers</c> (contract): the search term, in the body and never in the URL.</summary>
    private sealed record CustomerSearchInput(string Term);

    /// <summary>The most customers one till search returns (contract <c>maxItems</c> 20).</summary>
    private const int MaxTillResults = 20;

    /// <summary>The longest search term (contract <c>maxLength</c> 200).</summary>
    private const int MaxTermLength = 200;

    /// <summary>
    /// The customer holding a scanned card (FR-022, FR-023). The card must be the customer's current one: a replaced, deleted or anonymised
    /// card is <c>unknownCard</c> (404), a deactivated customer is <c>customerInactive</c> (409) with the display name for the till's message.
    /// </summary>
    private static async Task<IResult> LookupCard(HttpContext context, KilianDbContext db, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var request = context.Request;
        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var card = JsonBody.GetString(root, "cardNumber");
        if (card is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["cardNumber"] = ["required"] });
        }

        if (!IsCardNumber(card))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["cardNumber"] = ["invalid"] });
        }

        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.CardEan == card, cancellationToken);
        if (customer is null || customer.Status == CustomerStatus.Anonymised)
        {
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, extensions: new Dictionary<string, object?> { ["code"] = "unknownCard" });
        }

        if (customer.Status == CustomerStatus.Deactivated)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?> { ["code"] = "customerInactive", ["displayName"] = CustomerSummary.DisplayNameOf(customer) });
        }

        loggers.CreateLogger(LogCategory).LogInformation("Customer {Action} {CustomerId}", "CardLookup", customer.Id);
        var level = await ReadLevel(db, customer.DiscountLevelId, cancellationToken);
        return Results.Ok(TillCustomer.From(customer, level));
    }

    /// <summary>
    /// The till search (FR-024): every word of the term must match one of the nine attributes (case-insensitive substring; the wildcard
    /// characters are text, EF escapes them), over active customers, ordered by last name and first name, at most 20.
    /// </summary>
    private static async Task<IResult> SearchCustomers(HttpContext context, KilianDbContext db, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var request = context.Request;
        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var term = JsonBody.GetString(root, "term");
        if (term is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["term"] = ["required"] });
        }

        if (term.Length > MaxTermLength)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["term"] = ["tooLong"] });
        }

        var words = term.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["term"] = ["required"] });
        }

        IQueryable<Customer> matches = db.Customers.AsNoTracking().Where(c => c.Status == CustomerStatus.Active);
        foreach (var word in words)
        {
            matches = matches.Where(c =>
                c.FirstName!.Contains(word) || c.LastName!.Contains(word) || c.Street!.Contains(word) || c.HouseNumber!.Contains(word)
                || c.Plz!.Contains(word) || c.Place!.Contains(word) || c.Email!.Contains(word) || c.Phone!.Contains(word) || c.CardEan!.Contains(word));
        }

        var rows = await matches
            .OrderBy(c => c.LastName).ThenBy(c => c.FirstName).ThenBy(c => c.Id)
            .Take(MaxTillResults)
            .ToListAsync(cancellationToken);
        var levelIds = rows.Where(r => r.DiscountLevelId is not null).Select(r => r.DiscountLevelId!.Value).Distinct().ToList();
        var levels = levelIds.Count == 0
            ? new Dictionary<Guid, DiscountLevel>()
            : await db.DiscountLevels.AsNoTracking().Where(l => levelIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, cancellationToken);
        var items = rows
            .Select(r => TillCustomer.From(r, r.DiscountLevelId is { } levelId && levels.TryGetValue(levelId, out var level) ? level : null))
            .ToList();

        // The term is not logged: it is personal data (FR-046).
        loggers.CreateLogger(LogCategory).LogInformation("Customer {Action} {Count}", "Search", items.Count);
        return Results.Ok(items);
    }

    /// <summary>A card number as printed: exactly 13 ASCII digits (contract <c>cardNumber</c>).</summary>
    private static bool IsCardNumber(string card) => card.Length == 13 && card.All(c => c is >= '0' and <= '9');

    /// <summary>Matches per kind of the duplicate warning (R10).</summary>
    private const int MaxDuplicates = 5;

    private static async Task<IResult> QueryCustomers(HttpContext context, KilianDbContext db, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var request = context.Request;
        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var query = CustomerQuery.From(root);
        var errors = new Dictionary<string, string[]>(query.Validate());
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var filtered = Filtered(Shown(db, query), query);
        var total = await filtered.CountAsync(cancellationToken);
        var totalAll = await Shown(db, query).CountAsync(cancellationToken);
        var rows = await Sorted(filtered, query, db)
            .Skip((query.Page - 1) * CustomerQuery.PageSize)
            .Take(CustomerQuery.PageSize)
            .ToListAsync(cancellationToken);

        var levelIds = rows.Where(r => r.DiscountLevelId is not null).Select(r => r.DiscountLevelId!.Value).Distinct().ToList();
        var levels = levelIds.Count == 0
            ? new Dictionary<Guid, DiscountLevel>()
            : await db.DiscountLevels.AsNoTracking().Where(l => levelIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, cancellationToken);
        var items = rows
            .Select(r => CustomerSummary.From(r, r.DiscountLevelId is { } levelId && levels.TryGetValue(levelId, out var level) ? level : null))
            .ToList();

        loggers.CreateLogger(LogCategory).LogInformation("Customer {Action} {Count} {Total}", "Query", items.Count, total);
        return Results.Ok(new CustomerPage(items, query.Page, CustomerQuery.PageSize, total, totalAll));
    }

    /// <summary>The customers the list shows: active only, unless <c>includeInactive</c> (deactivated and anonymised customers too).</summary>
    private static IQueryable<Customer> Shown(KilianDbContext db, CustomerQuery query) =>
        query.IncludeInactive
            ? db.Customers.AsNoTracking()
            : db.Customers.AsNoTracking().Where(c => c.Status == CustomerStatus.Active);

    /// <summary>
    /// The column filters as one AND-combined condition that translates to SQL. Substring matches use the database's case-insensitive
    /// collation (R8); spaces and hyphens are ignored in card numbers and phone numbers.
    /// </summary>
    private static IQueryable<Customer> Filtered(IQueryable<Customer> customers, CustomerQuery query)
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
    private static IOrderedQueryable<Customer> Sorted(IQueryable<Customer> customers, CustomerQuery query, KilianDbContext db)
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

    private static async Task<IResult> FindDuplicates(HttpContext context, KilianDbContext db, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        // The body is optional for this check: anything but a JSON object is an empty query and answers two empty lists.
        var root = await JsonBody.ReadObjectAsync(context.Request, cancellationToken);
        var query = root is { } body ? DuplicateQuery.From(body) : new DuplicateQuery(null, null, null, null, null, null, null);
        var result = await Duplicates(db, query, cancellationToken);
        loggers.CreateLogger(LogCategory).LogInformation("Customer {Action} {ByNameCount} {ByAddressCount}", "Duplicates", result.ByName.Count, result.ByAddress.Count);
        return Results.Ok(result);
    }

    /// <summary>
    /// The customers with the same PLZ are loaded and compared with <see cref="DuplicateKeys"/> in memory (R10). Without a PLZ there is no
    /// check. The name key needs a first and a last name; the address key needs a street. The customer being edited is excluded.
    /// </summary>
    private static async Task<DuplicateResult> Duplicates(KilianDbContext db, DuplicateQuery query, CancellationToken cancellationToken)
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

    private sealed record CreateOutcome(IResult? Result, Customer? Customer, DiscountLevel? Level, bool Retry = false);

    private static async Task<IResult> CreateCustomer(
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var request = context.Request;
        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var input = CustomerInput.From(root);
        var errors = input.ValidateCreate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var normalised = input.Normalised();
        var supplied = normalised.CardNumber is { } typed ? CustomerCards.Validate(typed).Ean : null;
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());

        // A generated number can (very rarely) collide with a pre-printed one entered at the same moment: take the next counter then.
        for (var attempt = 1; ; attempt++)
        {
            var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(
                () => TryCreateAsync(db, time, actor, normalised, supplied, cancellationToken));
            if (outcome.Retry && attempt < MaxCardAttempts)
            {
                continue;
            }

            if (outcome.Result is not null)
            {
                return outcome.Result;
            }

            var customer = outcome.Customer!;
            loggers.CreateLogger(LogCategory).LogInformation("Customer {CustomerId} {Event}", customer.Id, HistoryEvent.Created);
            context.Response.Headers.ETag = ETags.Format(customer.RowVersion);
            return Results.Created($"/api/customers/{customer.Id}", await ViewOf(db, customer, outcome.Level, ShowActor(context, loggers), cancellationToken));
        }
    }

    private static async Task<CreateOutcome> TryCreateAsync(
        KilianDbContext db,
        TimeProvider time,
        CurrentUser actor,
        CustomerInput input,
        string? supplied,
        CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The level row is locked first (WITH UPDLOCK), so that DELETE /api/discount-levels/{id} cannot interleave.
        DiscountLevel? level = null;
        if (input.DiscountLevelGiven)
        {
            if (input.DiscountLevelGuid is { } levelId)
            {
                level = await db.LockAsync<DiscountLevel>(levelId, cancellationToken);
                if (level is null)
                {
                    return new CreateOutcome(LevelNotFound(), null, null);
                }
            }
        }
        else if (await db.DiscountLevels.AsNoTracking().Where(l => l.IsDefault).Select(l => (Guid?)l.Id).FirstOrDefaultAsync(cancellationToken) is { } defaultId)
        {
            level = await db.LockAsync<DiscountLevel>(defaultId, cancellationToken);
        }

        string ean;
        var origin = CardNumberOrigin.Supplied;
        if (supplied is not null)
        {
            if (await db.CustomerCardNumbers.AsNoTracking().AnyAsync(c => c.Ean == supplied, cancellationToken))
            {
                return new CreateOutcome(Refused("cardNumberTaken"), null, null);
            }

            ean = supplied;
        }
        else
        {
            if (await CustomerCards.NextAsync(db, cancellationToken) is not { } generated)
            {
                return new CreateOutcome(Refused("customerRangeExhausted"), null, null);
            }

            ean = generated;
            origin = CardNumberOrigin.Generated;
        }

        var number = (await db.Database.SqlQueryRaw<int>("SELECT NEXT VALUE FOR CustomerNumbers AS [Value]").ToListAsync(cancellationToken)).Single();
        var now = time.GetUtcNow();
        var customer = new Customer
        {
            Number = number,
            Status = CustomerStatus.Active,
            FirstName = input.FirstName,
            LastName = input.LastName,
            Street = input.Street,
            HouseNumber = input.HouseNumber,
            Plz = input.Plz,
            Place = input.Place,
            Email = input.Email,
            Phone = input.Phone,
            DiscountLevelId = level?.Id,
            CardEan = ean,
            CreatedAt = now,
        };
        db.Customers.Add(customer);
        db.CustomerCardNumbers.Add(new CustomerCardNumber { Ean = ean, CustomerId = customer.Id, Origin = origin, IssuedAt = now });
        db.HistoryEntries.Add(NewEntry(time, customer.Id, HistoryEvent.Created, actor, CustomerHistory.Created(customer, level)));
        try
        {
            // The customer, its card row and its history entry exist together or not at all.
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return supplied is not null
                ? new CreateOutcome(Refused("cardNumberTaken"), null, null)
                : new CreateOutcome(null, null, null, Retry: true);
        }

        return new CreateOutcome(null, customer, level);
    }

    private static async Task<IResult> GetCustomer(Guid id, HttpContext context, KilianDbContext db, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (customer is null)
        {
            return Preconditions.NotFound();
        }

        var level = await ReadLevel(db, customer.DiscountLevelId, cancellationToken);
        context.Response.Headers.ETag = ETags.Format(customer.RowVersion);
        return Results.Ok(await ViewOf(db, customer, level, ShowActor(context, loggers), cancellationToken));
    }

    private sealed record UpdateOutcome(IResult? Result, Customer? Customer, DiscountLevel? Level);

    private static async Task<IResult> UpdateCustomer(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Order (research R4): existence, If-Match presence, If-Match value, the state of the customer, then the body.
        var request = context.Request;
        var showActor = ShowActor(context, loggers);
        var current = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (Preconditions.Check(request, current?.RowVersion) is { } early)
        {
            return await StaleOr(early, current, request, db, showActor, context, cancellationToken);
        }

        if (StateRefusal(current!) is { } state)
        {
            return state;
        }

        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var input = CustomerInput.From(root);
        var errors = new Dictionary<string, string[]>(input.Validate());
        if (JsonBody.PresentFixed(root, "cardNumber").Count > 0)
        {
            // FR-015: the card number is replaced by its own endpoint, never by an update.
            errors["cardNumber"] = ["notChangeable"];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var normalised = input.Normalised();
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // Level first, then the customer (see the lock order above).
            DiscountLevel? newLevel = null;
            if (input.DiscountLevelGuid is { } levelId)
            {
                newLevel = await db.LockAsync<DiscountLevel>(levelId, cancellationToken);
                if (newLevel is null)
                {
                    return new UpdateOutcome(LevelNotFound(), null, null);
                }
            }

            var customer = await db.LockAsync<Customer>(id, cancellationToken);
            if (Preconditions.Check(request, customer?.RowVersion) is { } stale)
            {
                return new UpdateOutcome(await StaleOr(stale, customer, request, db, showActor, context, cancellationToken), null, null);
            }

            if (StateRefusal(customer!) is { } refused)
            {
                return new UpdateOutcome(refused, null, null);
            }

            var oldLevel = await ReadLevel(db, customer!.DiscountLevelId, cancellationToken);
            var before = new Customer
            {
                Id = customer.Id,
                FirstName = customer.FirstName,
                LastName = customer.LastName,
                Street = customer.Street,
                HouseNumber = customer.HouseNumber,
                Plz = customer.Plz,
                Place = customer.Place,
                Email = customer.Email,
                Phone = customer.Phone,
                CardEan = customer.CardEan,
                Status = customer.Status,
            };
            customer.FirstName = normalised.FirstName;
            customer.LastName = normalised.LastName;
            customer.Street = normalised.Street;
            customer.HouseNumber = normalised.HouseNumber;
            customer.Plz = normalised.Plz;
            customer.Place = normalised.Place;
            customer.Email = normalised.Email;
            customer.Phone = normalised.Phone;
            customer.DiscountLevelId = newLevel?.Id;
            var changes = CustomerHistory.Changed(before, oldLevel, customer, newLevel);
            if (changes.Count == 0)
            {
                // Nothing happened: no write, no history entry, same ETag.
                return new UpdateOutcome(null, customer, newLevel);
            }

            db.HistoryEntries.Add(NewEntry(time, id, HistoryEvent.Changed, actor, changes));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            loggers.CreateLogger(LogCategory).LogInformation("Customer {CustomerId} {Event}", id, HistoryEvent.Changed);
            return new UpdateOutcome(null, customer, newLevel);
        });

        if (outcome.Result is not null)
        {
            return outcome.Result;
        }

        context.Response.Headers.ETag = ETags.Format(outcome.Customer!.RowVersion);
        return Results.Ok(await ViewOf(db, outcome.Customer, outcome.Level, showActor, cancellationToken));
    }

    /// <summary>
    /// A stale <c>If-Match</c> answers 412 with the current state of the customer in the body (and its ETag), so that the user sees what
    /// changed in between; every other refusal is returned as it is.
    /// </summary>
    private static async Task<IResult> StaleOr(
        IResult refusal,
        Customer? current,
        HttpRequest request,
        KilianDbContext db,
        bool showActor,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        if (current is null || ETags.ParseIfMatch(request.Headers.IfMatch.ToString(), out _) == IfMatchResult.Missing)
        {
            return refusal;
        }

        var level = await ReadLevel(db, current.DiscountLevelId, cancellationToken);
        context.Response.Headers.ETag = ETags.Format(current.RowVersion);
        var details = await ViewOf(db, current, level, showActor, cancellationToken);
        return Results.Json(details, HistoryEndpoints.Json, ProblemJson, StatusCodes.Status412PreconditionFailed);
    }

    /// <summary>409 <c>customerInactive</c> / <c>customerAnonymised</c> (FR-042); <c>null</c> for an active customer.</summary>
    private static IResult? StateRefusal(Customer customer) => customer.Status switch
    {
        CustomerStatus.Deactivated => Refused("customerInactive"),
        CustomerStatus.Anonymised => Refused("customerAnonymised"),
        _ => null,
    };

    private static IResult Refused(string code) =>
        Results.Problem(statusCode: StatusCodes.Status409Conflict, extensions: new Dictionary<string, object?> { ["code"] = code });

    private static IResult LevelNotFound() =>
        Results.ValidationProblem(new Dictionary<string, string[]> { ["discountLevelId"] = ["notFound"] });

    private static async Task<DiscountLevel?> ReadLevel(KilianDbContext db, Guid? levelId, CancellationToken cancellationToken) =>
        levelId is { } id ? await db.DiscountLevels.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, cancellationToken) : null;

    /// <summary>Whether the caller may see who changed a customer: the holders of <c>customers.manage</c>.</summary>
    private static bool ShowActor(HttpContext context, ILoggerFactory loggers) =>
        CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>()).Permissions.Contains(Permissions.CustomersManage);

    /// <summary>The details of one customer: revenue (FR-035), sale counts and the created and last-changed stamps.</summary>
    private static async Task<CustomerDetails> ViewOf(KilianDbContext db, Customer customer, DiscountLevel? level, bool showActor, CancellationToken cancellationToken)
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
    /// cancellation reverses it (the unique <c>CancelsTransactionId</c>).
    /// </summary>
    private static async Task<IResult> GetCustomerSales(Guid id, int? page, KilianDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Customers.AsNoTracking().AnyAsync(c => c.Id == id, cancellationToken))
        {
            return Preconditions.NotFound();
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
        return Results.Ok(new CustomerSalesPage(items, current, CustomerSalesPageSize, total));
    }

    /// <summary>The body of <c>POST /api/customers/{id}/card-labels</c>: the client's <c>jobId</c>, the printer and the count (1–50).</summary>
    public sealed record CustomerCardLabelRequest(Guid JobId, Guid PrinterId, int Count);

    /// <summary>
    /// The card number of an active customer as a price-free label (feature 015, US6; FR-047, FR-048). Order: existence, the state of the
    /// customer (409 <c>customerInactive</c> / <c>customerAnonymised</c>), the body, then the printer checks and the job of
    /// <see cref="LabelPrintService"/>. The log holds the customer id only (FR-046).
    /// </summary>
    private static async Task<IResult> PrintCardLabels(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        LabelPrintService labels,
        CancellationToken cancellationToken)
    {
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (customer is null)
        {
            return Preconditions.NotFound();
        }

        if (StateRefusal(customer) is { } refusal)
        {
            return refusal;
        }

        if (!context.Request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(context.Request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var (request, error) = ReadCardLabelRequest(root);
        if (error is { } problem)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { [problem.Field] = [problem.Code] });
        }

        var card = request!;
        var actor = context.User.FindFirst("oid")?.Value ?? string.Empty;
        return await labels.PrintCardLabelAsync(card.JobId, card.PrinterId, id, customer.CardEan!, card.Count, actor, cancellationToken);
    }

    /// <summary>The first validation error of a card label body (field and code, as the label print); the request when there is none.</summary>
    private static (CustomerCardLabelRequest? Value, (string Field, string Code)? Error) ReadCardLabelRequest(JsonElement root)
    {
        if (!root.TryGetProperty("jobId", out var jobElement) || jobElement.ValueKind == JsonValueKind.Null)
        {
            return (null, ("jobId", "required"));
        }

        if (jobElement.ValueKind != JsonValueKind.String || !Guid.TryParse(jobElement.GetString(), out var jobId))
        {
            return (null, ("jobId", "invalidFormat"));
        }

        if (!root.TryGetProperty("printerId", out var printerElement) || printerElement.ValueKind == JsonValueKind.Null)
        {
            return (null, ("printerId", "required"));
        }

        if (printerElement.ValueKind != JsonValueKind.String || !Guid.TryParse(printerElement.GetString(), out var printerId))
        {
            return (null, ("printerId", "invalidFormat"));
        }

        if (!root.TryGetProperty("count", out var countElement) || countElement.ValueKind == JsonValueKind.Null)
        {
            return (null, ("count", "required"));
        }

        if (countElement.ValueKind != JsonValueKind.Number || !countElement.TryGetDecimal(out var count) || count != decimal.Truncate(count))
        {
            return (null, ("count", "notWholeNumber"));
        }

        if (count < MinCardLabels || count > MaxCardLabels)
        {
            return (null, ("count", "outOfRange"));
        }

        return (new CustomerCardLabelRequest(jobId, printerId, (int)count), null);
    }

    private static HistoryEntry NewEntry(TimeProvider time, Guid id, HistoryEvent historyEvent, CurrentUser actor, IReadOnlyList<HistoryChange> changes) =>
        new()
        {
            EntityType = HistoryEntityType.Customer,
            EntityId = id,
            Event = historyEvent,
            OccurredAt = time.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(changes, HistoryEndpoints.Json),
        };
}
