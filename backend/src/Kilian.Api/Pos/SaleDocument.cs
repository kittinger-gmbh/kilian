using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kilian.Api.Pos;

/// <summary>
/// Request of <c>recordSale</c> (contract <c>SaleInput</c>, research R6): the client-generated <paramref name="Id"/> makes a repeat
/// idempotent; the lines are the basket as shown (unit prices as shown when added); totals sent by the client are not part of the
/// request and are recomputed on the server (research R7). Nullable members are the ones the contract marks as required, so a missing
/// value reaches the validation as <c>required</c> instead of a default. <paramref name="Customer"/> is the customer snapshot the till
/// took when the customer was linked (<c>null</c> for a sale without customer, and for 010 clients).
/// </summary>
public sealed record SaleInput(
    Guid Id,
    IReadOnlyList<SaleLineInput>? Lines,
    DiscountInput? Discount,
    string? PaymentMethod,
    decimal? Given,
    SaleCustomerInput? Customer = null);

/// <summary>
/// One basket line of a sale request (contract <c>SaleLineInput</c>). A negative <paramref name="Count"/> is a return line.
/// The customer fields (feature 015): <paramref name="LineDiscountPercent"/> is the percent entered or defaulted (mutually exclusive with
/// <paramref name="LineDiscount"/>); <paramref name="LineDiscountSource"/> is <see cref="LineDiscountSource.CustomerDefault"/> for a line
/// carrying the customer default, else <see cref="LineDiscountSource.Entered"/> (a removal is entered with 0); a 010 client sends neither
/// and gets entered and eligible.
/// <paramref name="PriceEntered"/> (feature 017, research R9) is not recorded: it only survives in the stored request of a card payment, so a
/// restored basket can still correct the price.
/// </summary>
public sealed record SaleLineInput(
    Guid ArticleId,
    decimal? Count,
    decimal? UnitPrice,
    decimal? LineDiscount,
    string? Ean,
    decimal? LineDiscountPercent = null,
    [property: JsonConverter(typeof(LineDiscountSourceNameConverter))] LineDiscountSource LineDiscountSource = LineDiscountSource.Entered,
    bool CustomerDiscountEligible = true,
    bool PriceEntered = false);

/// <summary>The customer snapshot of a sale request (contract <c>SaleCustomerInput</c>): the id and the discount the till showed at link time.</summary>
public sealed record SaleCustomerInput(Guid Id, decimal DiscountPercent, string? DiscountLevelName);

/// <summary>The transaction discount of a sale request (contract <c>DiscountInput</c>): euros or percent.</summary>
public sealed record DiscountInput(string? Kind, decimal? Value);

/// <summary>
/// Validation of a sale request (data-model "Validation codes", FR-017, FR-019, FR-025): field → codes, empty when the request is valid.
/// The transaction discount is not validated here (US6); a <c>given</c> amount is checked against the total only when no discount is sent.
/// The recorder recomputes the total with <see cref="PosMath"/> and checks again (research R6). Whether an article may be on several lines
/// depends on its category (commission goods, feature 017 research R8), so <c>duplicateArticle</c> is not checked here but by
/// <see cref="SaleRecorder.CheckAsync"/> and <see cref="SaleRecorder.RecordAsync"/>.
/// </summary>
public static class SaleDocument
{
    /// <summary>Most lines of one basket (contract <c>maxItems</c> 200).</summary>
    public const int MaxLines = 200;

    /// <summary>Largest count in absolute value (FR-017).</summary>
    public const decimal MaxCount = 999.9m;

    /// <summary>Largest summed count of one article in absolute value: what the one stock movement line of the article can hold.</summary>
    public const decimal MaxArticleCount = 99999.9m;

    /// <summary>Largest unit price (contract <c>SaleLineInput</c>, FR-016).</summary>
    public const decimal MaxUnitPrice = 99999.99m;

    /// <summary>Validates a sale request; the result maps a field (<c>lines[0].count</c>, <c>given</c>) to its codes.</summary>
    public static IReadOnlyDictionary<string, string[]> Validate(SaleInput input)
    {
        var errors = new ErrorBag();
        var lines = input.Lines;
        if (lines is null || lines.Count == 0)
        {
            errors.Add("lines", "required");
        }
        else
        {
            if (lines.Count > MaxLines)
            {
                errors.Add("lines", "tooMany");
            }

            if (input.Customer is { } customer)
            {
                ValidateCustomer(customer, errors);
            }

            var allLinesValid = true;
            for (var index = 0; index < lines.Count; index++)
            {
                allLinesValid &= ValidateLine(lines[index], $"lines[{index}]", input.Customer is not null, errors);
            }

            // The sum goes into one stock movement line; above its precision the sale could not be recorded, so it must not reach a terminal.
            if (allLinesValid && lines.Count <= MaxLines
                && lines.GroupBy(line => line.ArticleId).Any(group => Math.Abs(group.Sum(line => line.Count!.Value)) > MaxArticleCount))
            {
                errors.Add("lines", "outOfRange");
            }

            if (input.Discount is { } discount && allLinesValid)
            {
                ValidateDiscount(discount, lines, errors);
            }

            // The total without a transaction discount; with a discount the recorder checks <c>given</c> against the discounted total (US6).
            // A percent line discount is computed from the line amount (PosMath, R5), like the recorder does.
            if (input.Given is { } given && input.Discount is null && allLinesValid)
            {
                var total = lines.Sum(LineTotalOf);
                if (total <= 0m)
                {
                    errors.Add("given", "notAllowed");
                }
                else if (given < total)
                {
                    errors.Add("given", "belowTotal");
                }
            }
        }

        return errors.ToDictionary();
    }

    /// <summary>
    /// The line discount in euros of a valid line: with a percent <see cref="PosMath.LinePercentDiscount"/> (the server computes the euros, R5),
    /// else the amount sent (0 when none).
    /// </summary>
    internal static decimal LineDiscountOf(SaleLineInput line) =>
        line.LineDiscountPercent is { } percent
            ? PosMath.LinePercentDiscount(line.Count!.Value, line.UnitPrice!.Value, percent)
            : line.LineDiscount ?? 0m;

    /// <summary>The line total before the transaction discount of a valid line (count, unit price and line discount all passed).</summary>
    internal static decimal LineTotalOf(SaleLineInput line) =>
        PosMath.LineTotal(line.Count!.Value, line.UnitPrice!.Value, LineDiscountOf(line));

    /// <summary>
    /// Checks the transaction discount (FR-020, data-model "Validation codes"): <c>discount</c> → <c>outOfRange</c> (kind unknown, value at or
    /// below 0, percent above 100), <c>tooManyDecimals</c>, <c>withReturns</c> (any return line), <c>exceedsSubtotal</c> (amount above the
    /// subtotal after line discounts). Only called for lines that passed.
    /// </summary>
    private static void ValidateDiscount(DiscountInput discount, IReadOnlyList<SaleLineInput> lines, ErrorBag errors)
    {
        var subtotal = lines.Sum(LineTotalOf);
        var isAmount = discount.Kind == "amount";
        var isPercent = discount.Kind == "percent";
        if ((!isAmount && !isPercent) || discount.Value is not { } value || value <= 0m)
        {
            errors.Add("discount", "outOfRange");
        }
        else if (decimal.Round(value, 2) != value)
        {
            errors.Add("discount", "tooManyDecimals");
        }
        else if (lines.Any(line => line.Count < 0m))
        {
            errors.Add("discount", "withReturns");
        }
        else if (isPercent && value > 100m)
        {
            errors.Add("discount", "outOfRange");
        }
        else if (isAmount && value > subtotal)
        {
            errors.Add("discount", "exceedsSubtotal");
        }
    }

    /// <summary>
    /// Checks the customer snapshot (contract <c>SaleCustomerInput</c>): the percent is 0 to 100 with at most two decimals. Whether the
    /// customer exists and is active is the recorder's question (<c>customerNotFound</c>, <c>customerInactive</c>).
    /// </summary>
    private static void ValidateCustomer(SaleCustomerInput customer, ErrorBag errors)
    {
        var percent = customer.DiscountPercent;
        if (percent < 0m || percent > 100m)
        {
            errors.Add("customer.discountPercent", "outOfRange");
        }
        else if (decimal.Round(percent, 2) != percent)
        {
            errors.Add("customer.discountPercent", "tooManyDecimals");
        }
    }

    /// <summary>Checks one line; returns <c>false</c> when any of its fields has a code.</summary>
    private static bool ValidateLine(SaleLineInput line, string path, bool hasCustomer, ErrorBag errors)
    {
        var valid = true;
        void Fail(string field, string code)
        {
            errors.Add($"{path}.{field}", code);
            valid = false;
        }

        var count = line.Count;
        if (count is null)
        {
            Fail("count", "required");
        }
        else if (count == 0m)
        {
            Fail("count", "zero");
        }
        else if (Math.Abs(count.Value) > MaxCount)
        {
            Fail("count", "outOfRange");
        }
        else if (decimal.Round(count.Value, 1) != count.Value)
        {
            Fail("count", "tooManyDecimals");
        }

        var price = line.UnitPrice;
        if (price is null)
        {
            Fail("unitPrice", "required");
        }
        else if (price <= 0m || price > MaxUnitPrice)
        {
            Fail("unitPrice", "outOfRange");
        }
        else if (decimal.Round(price.Value, 2) != price.Value)
        {
            Fail("unitPrice", "tooManyDecimals");
        }

        if (line.LineDiscount is { } discount)
        {
            if (discount < 0m)
            {
                Fail("lineDiscount", "negative");
            }
            else if (decimal.Round(discount, 2) != discount)
            {
                Fail("lineDiscount", "tooManyDecimals");
            }
            else if (IsCount(count) && IsUnitPrice(price)
                && discount > Math.Abs(PosMath.LineAmount(count!.Value, price!.Value)))
            {
                Fail("lineDiscount", "exceedsLine");
            }
        }

        if (line.LineDiscountPercent is { } percent)
        {
            // An amount and a percent are mutually exclusive; an amount of 0 is the explicit "none" and is not an amount.
            if (line.LineDiscount is { } amount && amount != 0m)
            {
                Fail("lineDiscount", "lineDiscount.ambiguous");
            }

            if (percent <= 0m || percent > 100m)
            {
                Fail("lineDiscountPercent", "lineDiscountPercent.outOfRange");
            }
            else if (decimal.Round(percent, 2) != percent)
            {
                Fail("lineDiscountPercent", "lineDiscountPercent.tooManyDecimals");
            }
        }

        if (line.LineDiscountSource == LineDiscountSource.CustomerDefault && !hasCustomer)
        {
            Fail("lineDiscountSource", "lineDiscount.noCustomer");
        }

        return valid;
    }

    /// <summary>A count that passes the rules of <see cref="ValidateLine"/> (non-zero, at most 999,9 in absolute value, one decimal).</summary>
    private static bool IsCount(decimal? count) =>
        count is { } value && value != 0m && Math.Abs(value) <= MaxCount && decimal.Round(value, 1) == value;

    /// <summary>A unit price that passes the rules of <see cref="ValidateLine"/> (above 0, at most 99.999,99, two decimals).</summary>
    private static bool IsUnitPrice(decimal? price) =>
        price is { } value && value > 0m && value <= MaxUnitPrice && decimal.Round(value, 2) == value;

    /// <summary>Collects the codes per field; a field keeps each code once, in the order they were found.</summary>
    private sealed class ErrorBag
    {
        private readonly Dictionary<string, List<string>> _codes = new(StringComparer.Ordinal);

        public void Add(string field, string code)
        {
            if (!_codes.TryGetValue(field, out var codes))
            {
                codes = [];
                _codes[field] = codes;
            }

            if (!codes.Contains(code))
            {
                codes.Add(code);
            }
        }

        public IReadOnlyDictionary<string, string[]> ToDictionary() =>
            _codes.ToDictionary(entry => entry.Key, entry => entry.Value.ToArray(), StringComparer.Ordinal);
    }
}

/// <summary>The contract names of <see cref="LineDiscountSource"/> in a stored sale request: <c>entered</c> and <c>customer</c> (none reads and writes as entered).</summary>
internal sealed class LineDiscountSourceNameConverter : JsonConverter<LineDiscountSource>
{
    public override LineDiscountSource Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String && reader.GetString() == "customer" ? LineDiscountSource.CustomerDefault : LineDiscountSource.Entered;

    public override void Write(Utf8JsonWriter writer, LineDiscountSource value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value == LineDiscountSource.CustomerDefault ? "customer" : "entered");
}
