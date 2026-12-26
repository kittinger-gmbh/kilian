using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace Kilian.Api.Pos;

/// <summary>
/// The register's sale operations (<c>/api/pos/registers/{id}/...</c>; US1): <c>recordSale</c> finalizes a basket (<see cref="SaleRecorder"/>),
/// <c>getRegisterTransaction</c> reads one transaction. Bodies are read by hand (see the vendor endpoints) with a 64 KB limit; a body that is
/// not JSON is 415, a JSON body that is not an object 400 <c>invalidBody</c>.
/// </summary>
public static partial class SaleEndpoints
{
    private const string ProblemJson = "application/problem+json";
    private const string LoggerName = "Kilian.Api.Pos";
    private const int MaxBodyBytes = 64 * 1024;
    private const int MaxCancelBodyBytes = 4 * 1024;

    public static IEndpointRouteBuilder MapPos(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/pos/registers");
        CardPaymentEndpoints.Map(group);

        group.MapPost("/{id:guid}/sales", RecordSale)
            .WithName("recordSale")
            .WithSummary("Finalize a basket as a sale (idempotent by body id)")
            .Produces<RegisterTransactionDetails>(StatusCodes.Status201Created)
            .Produces<RegisterTransactionDetails>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(SaleInput)))
            .RequireAuthorization(Permissions.PosSell);

        group.MapGet("/{id:guid}/transactions/{transactionId:guid}", GetTransaction)
            .WithName("getRegisterTransaction")
            .WithSummary("One transaction of the register with its lines, totals and payment")
            .Produces<RegisterTransactionDetails>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.PosSell)
            .RequireAuthorization(Permissions.RegistersView);

        group.MapPost("/{id:guid}/transactions/{transactionId:guid}/cancel", CancelSale)
            .WithName("cancelSale")
            .WithSummary("Record the cancellation (Storno) of a sale (idempotent by body id)")
            .Produces<RegisterTransactionDetails>(StatusCodes.Status201Created)
            .Produces<RegisterTransactionDetails>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithMetadata(new RequestSizeLimitAttribute(MaxCancelBodyBytes))
            .RequireAuthorization(Permissions.PosSell);

        Receipts.ReceiptEndpoints.Map(group);
        CashMovementEndpoints.Map(group);
        CommissionArticleEndpoints.Map(endpoints);
        OverviewEndpoints.Map(group);
        DayClosingEndpoints.Map(group);

        return endpoints;
    }

    private static async Task<IResult> RecordSale(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        ILoggerFactory loggers,
        Fiscal.FiscalNotifier fiscal,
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

        var (input, errors) = Read(root);
        if (errors.Count == 0)
        {
            foreach (var (field, codes) in SaleDocument.Validate(input))
            {
                errors[field] = codes;
            }
        }

        if (errors.Count == 0)
        {
            foreach (var (field, codes) in SaleRecorder.ValidateDiscount(input))
            {
                errors[field] = codes;
            }
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var logger = loggers.CreateLogger(LoggerName);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var outcome = await SaleRecorder.RecordAsync(id, input, actor, db, clock, time, logger, fiscal, cancellationToken);
        if (outcome.Refusal is { } refusal)
        {
            return refusal.ToResult();
        }

        var details = await RegisterTransactionDetails.LoadAsync(db, id, outcome.TransactionId!.Value, cancellationToken);
        return outcome.Created
            ? Results.Created($"/api/pos/registers/{id}/transactions/{details!.Id}", details)
            : Results.Ok(details);
    }

    private static async Task<IResult> CancelSale(
        Guid id,
        Guid transactionId,
        HttpContext context,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        ILoggerFactory loggers,
        Kilian.Api.SumUp.ISumUpClient sumUp,
        Fiscal.FiscalNotifier fiscal,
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

        if (!Guid.TryParse(JsonBody.GetString(root, "id"), out var cancellationId) || cancellationId == Guid.Empty)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["id"] = ["required"] });
        }

        var logger = loggers.CreateLogger(LoggerName);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var outcome = await SaleRecorder.CancelAsync(id, transactionId, cancellationId, actor, db, clock, time, logger, fiscal, cancellationToken, sumUp);
        if (outcome.Refusal is { } refusal)
        {
            return refusal.ToResult();
        }

        var details = await RegisterTransactionDetails.LoadAsync(db, id, outcome.TransactionId!.Value, cancellationToken);
        return outcome.Created
            ? Results.Created($"/api/pos/registers/{id}/transactions/{details!.Id}", details)
            : Results.Ok(details);
    }

    private static async Task<IResult> GetTransaction(Guid id, Guid transactionId, KilianDbContext db, CancellationToken cancellationToken) =>
        await RegisterTransactionDetails.LoadAsync(db, id, transactionId, cancellationToken) is { } details
            ? Results.Ok(details)
            : Preconditions.NotFound();

    /// <summary>
    /// Reads the body leniently: a missing member, <c>null</c> or a value of the wrong JSON type counts as absent. Returns the request and the
    /// shape errors that <see cref="SaleDocument.Validate"/> cannot see (<c>id</c>, <c>paymentMethod</c>, <c>articleId</c>, <c>ean</c>).
    /// </summary>
    internal static (SaleInput Input, Dictionary<string, string[]> Errors) Read(JsonElement root, bool paymentMethodRequired = true)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var id = Guid.TryParse(JsonBody.GetString(root, "id"), out var parsedId) ? parsedId : Guid.Empty;
        if (id == Guid.Empty)
        {
            errors["id"] = ["required"];
        }

        var payment = JsonBody.GetString(root, "paymentMethod");
        if (!paymentMethodRequired)
        {
            // The sale inside a card payment start: the payment method and the amount given are ignored there.
            payment = null;
        }
        else if (payment is null)
        {
            errors["paymentMethod"] = ["required"];
        }
        else if (payment != "cash")
        {
            errors["paymentMethod"] = ["invalid"];
        }

        List<SaleLineInput>? lines = null;
        if (root.TryGetProperty("lines", out var linesElement) && linesElement.ValueKind == JsonValueKind.Array)
        {
            lines = [];
            var index = 0;
            foreach (var element in linesElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object)
                {
                    errors[$"lines[{index}]"] = ["invalid"];
                    lines.Add(new SaleLineInput(Guid.Empty, null, null, null, null));
                }
                else
                {
                    var articleId = Guid.TryParse(JsonBody.GetString(element, "articleId"), out var parsedArticle) ? parsedArticle : Guid.Empty;
                    if (articleId == Guid.Empty)
                    {
                        errors[$"lines[{index}].articleId"] = ["required"];
                    }

                    var ean = JsonBody.GetString(element, "ean");
                    if (ean is not null && !EanPattern().IsMatch(ean))
                    {
                        errors[$"lines[{index}].ean"] = ["invalid"];
                    }

                    var source = LineDiscountSource.Entered;
                    var sourceName = JsonBody.GetString(element, "lineDiscountSource");
                    if (sourceName == "customer")
                    {
                        source = LineDiscountSource.CustomerDefault;
                    }
                    else if (sourceName is not (null or "entered"))
                    {
                        errors[$"lines[{index}].lineDiscountSource"] = ["invalid"];
                    }

                    lines.Add(new SaleLineInput(
                        articleId,
                        JsonBody.GetDecimal(element, "count"),
                        JsonBody.GetDecimal(element, "unitPrice"),
                        JsonBody.GetDecimal(element, "lineDiscount"),
                        ean,
                        JsonBody.GetDecimal(element, "lineDiscountPercent"),
                        source,
                        JsonBody.GetBoolean(element, "customerDiscountEligible") ?? true,
                        JsonBody.GetBoolean(element, "priceEntered") ?? false));
                }

                index++;
            }
        }

        DiscountInput? discount = null;
        if (root.TryGetProperty("discount", out var discountElement) && discountElement.ValueKind == JsonValueKind.Object)
        {
            discount = new DiscountInput(JsonBody.GetString(discountElement, "kind"), JsonBody.GetDecimal(discountElement, "value"));
        }

        SaleCustomerInput? customer = null;
        if (root.TryGetProperty("customer", out var customerElement) && customerElement.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined)
        {
            if (customerElement.ValueKind != JsonValueKind.Object)
            {
                errors["customer"] = ["invalid"];
            }
            else
            {
                var customerId = Guid.TryParse(JsonBody.GetString(customerElement, "id"), out var parsedCustomer) ? parsedCustomer : Guid.Empty;
                if (customerId == Guid.Empty)
                {
                    errors["customer.id"] = ["required"];
                }

                var percent = JsonBody.GetDecimal(customerElement, "discountPercent");
                if (percent is null)
                {
                    errors["customer.discountPercent"] = ["required"];
                }

                customer = new SaleCustomerInput(customerId, percent ?? 0m, JsonBody.GetString(customerElement, "discountLevelName"));
            }
        }

        return (new SaleInput(id, lines, discount, payment, paymentMethodRequired ? JsonBody.GetDecimal(root, "given") : null, customer), errors);
    }

    [GeneratedRegex("^[0-9]{13}$", RegexOptions.CultureInvariant)]
    private static partial Regex EanPattern();
}
