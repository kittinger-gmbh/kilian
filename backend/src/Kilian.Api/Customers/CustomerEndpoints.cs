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
        var level = await CustomerQueries.ReadLevel(db, customer.DiscountLevelId, cancellationToken);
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

        var filtered = CustomerQueries.Filtered(CustomerQueries.Shown(db, query), query);
        var total = await filtered.CountAsync(cancellationToken);
        var totalAll = await CustomerQueries.Shown(db, query).CountAsync(cancellationToken);
        var rows = await CustomerQueries.Sorted(filtered, query, db)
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

    private static async Task<IResult> FindDuplicates(HttpContext context, KilianDbContext db, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        // The body is optional for this check: anything but a JSON object is an empty query and answers two empty lists.
        var root = await JsonBody.ReadObjectAsync(context.Request, cancellationToken);
        var query = root is { } body ? DuplicateQuery.From(body) : new DuplicateQuery(null, null, null, null, null, null, null);
        var result = await CustomerQueries.Duplicates(db, query, cancellationToken);
        loggers.CreateLogger(LogCategory).LogInformation("Customer {Action} {ByNameCount} {ByAddressCount}", "Duplicates", result.ByName.Count, result.ByAddress.Count);
        return Results.Ok(result);
    }

    private static async Task<IResult> CreateCustomer(
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var outcome = await CustomerService.CreateAsync(RequestOf(context.Request), context.User, db, time, loggers, cancellationToken);
        if (outcome.Refusal is { } refusal)
        {
            return refusal.ToResult();
        }

        var customer = outcome.Customer!;
        context.Response.Headers.ETag = ETags.Format(customer.RowVersion);
        return Results.Created($"/api/customers/{customer.Id}", await CustomerQueries.ViewOf(db, customer, outcome.Level, ShowActor(context, loggers), cancellationToken));
    }

    private static async Task<IResult> GetCustomer(Guid id, HttpContext context, KilianDbContext db, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (customer is null)
        {
            return Preconditions.NotFound();
        }

        var level = await CustomerQueries.ReadLevel(db, customer.DiscountLevelId, cancellationToken);
        context.Response.Headers.ETag = ETags.Format(customer.RowVersion);
        return Results.Ok(await CustomerQueries.ViewOf(db, customer, level, ShowActor(context, loggers), cancellationToken));
    }

    private static async Task<IResult> UpdateCustomer(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var showActor = ShowActor(context, loggers);
        var outcome = await CustomerService.UpdateAsync(id, RequestOf(context.Request), context.User, showActor, db, time, loggers, cancellationToken);
        if (outcome.StaleBody is { } stale)
        {
            context.Response.Headers.ETag = ETags.Format(outcome.Customer!.RowVersion);
            return Results.Json(stale, HistoryEndpoints.Json, ProblemJson, StatusCodes.Status412PreconditionFailed);
        }

        if (outcome.Refusal is { } refusal)
        {
            return refusal.ToResult();
        }

        context.Response.Headers.ETag = ETags.Format(outcome.Customer!.RowVersion);
        return Results.Ok(await CustomerQueries.ViewOf(db, outcome.Customer, outcome.Level, showActor, cancellationToken));
    }

    /// <summary>
    /// The sales and cancellations linked to the customer, newest first, 50 per page (FR-034). A sale is flagged <c>cancelled</c> when a
    /// cancellation reverses it (the unique <c>CancelsTransactionId</c>).
    /// </summary>
    private static async Task<IResult> GetCustomerSales(Guid id, int? page, KilianDbContext db, CancellationToken cancellationToken) =>
        await CustomerQueries.SalesPageAsync(db, id, page, cancellationToken) is { } sales ? Results.Ok(sales) : Preconditions.NotFound();

    /// <summary>What the service needs of the request: the <c>If-Match</c> value, the content type and the body, read only when asked.</summary>
    private static CustomerRequest RequestOf(HttpRequest request) =>
        new(request.Headers.IfMatch.ToString(), request.HasJsonContentType(), cancellationToken => JsonBody.ReadObjectAsync(request, cancellationToken));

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

        var level = await CustomerQueries.ReadLevel(db, current.DiscountLevelId, cancellationToken);
        context.Response.Headers.ETag = ETags.Format(current.RowVersion);
        var details = await CustomerQueries.ViewOf(db, current, level, showActor, cancellationToken);
        return Results.Json(details, HistoryEndpoints.Json, ProblemJson, StatusCodes.Status412PreconditionFailed);
    }

    private static IResult Refused(string code) =>
        Results.Problem(statusCode: StatusCodes.Status409Conflict, extensions: new Dictionary<string, object?> { ["code"] = code });

    /// <summary>Whether the caller may see who changed a customer: the holders of <c>customers.manage</c>.</summary>
    private static bool ShowActor(HttpContext context, ILoggerFactory loggers) =>
        CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>()).Permissions.Contains(Permissions.CustomersManage);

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

        if (CustomerService.StateRefusal(customer) is { } refusal)
        {
            return refusal.ToResult();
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
}
