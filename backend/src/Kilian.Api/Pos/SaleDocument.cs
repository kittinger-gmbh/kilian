namespace Kilian.Api.Pos;

/// <summary>
/// Request of <c>recordSale</c> (contract <c>SaleInput</c>, research R6): the client-generated <paramref name="Id"/> makes a repeat
/// idempotent; the lines are the basket as shown (unit prices as shown when added); totals sent by the client are not part of the
/// request and are recomputed on the server (research R7). Nullable members are the ones the contract marks as required, so a missing
/// value reaches the validation as <c>required</c> instead of a default.
/// </summary>
public sealed record SaleInput(
    Guid Id,
    IReadOnlyList<SaleLineInput>? Lines,
    DiscountInput? Discount,
    string? PaymentMethod,
    decimal? Given);

/// <summary>One basket line of a sale request (contract <c>SaleLineInput</c>). A negative <paramref name="Count"/> is a return line.</summary>
public sealed record SaleLineInput(
    Guid ArticleId,
    decimal? Count,
    decimal? UnitPrice,
    decimal? LineDiscount,
    string? Ean);

/// <summary>The transaction discount of a sale request (contract <c>DiscountInput</c>): euros or percent.</summary>
public sealed record DiscountInput(string? Kind, decimal? Value);

/// <summary>
/// Validation of a sale request (data-model "Validation codes", FR-017, FR-019, FR-025): field → codes, empty when the request is valid.
/// The transaction discount is not validated here (US6); a <c>given</c> amount is checked against the total only when no discount is sent.
/// The recorder recomputes the total with <see cref="PosMath"/> and checks again (research R6).
/// </summary>
public static class SaleDocument
{
    /// <summary>Most lines of one basket (contract <c>maxItems</c> 200).</summary>
    public const int MaxLines = 200;

    /// <summary>Largest count in absolute value (FR-017).</summary>
    public const decimal MaxCount = 999.9m;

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

            if (lines.GroupBy(line => line.ArticleId).Any(group => group.Count() > 1))
            {
                errors.Add("lines", "duplicateArticle");
            }

            var allLinesValid = true;
            for (var index = 0; index < lines.Count; index++)
            {
                allLinesValid &= ValidateLine(lines[index], $"lines[{index}]", errors);
            }

            if (input.Discount is { } discount && allLinesValid)
            {
                ValidateDiscount(discount, lines, errors);
            }

            // The total without a transaction discount; with a discount the recorder checks <c>given</c> against the discounted total (US6).
            if (input.Given is { } given && input.Discount is null && allLinesValid)
            {
                var total = lines.Sum(line => PosMath.LineTotal(line.Count!.Value, line.UnitPrice!.Value, line.LineDiscount ?? 0m));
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
    /// Checks the transaction discount (FR-020, data-model "Validation codes"): <c>discount</c> → <c>outOfRange</c> (kind unknown, value at or
    /// below 0, percent above 100), <c>tooManyDecimals</c>, <c>withReturns</c> (any return line), <c>exceedsSubtotal</c> (amount above the
    /// subtotal after line discounts). Only called for lines that passed.
    /// </summary>
    private static void ValidateDiscount(DiscountInput discount, IReadOnlyList<SaleLineInput> lines, ErrorBag errors)
    {
        var subtotal = lines.Sum(line => PosMath.LineTotal(line.Count!.Value, line.UnitPrice!.Value, line.LineDiscount ?? 0m));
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

    /// <summary>Checks one line; returns <c>false</c> when any of its fields has a code.</summary>
    private static bool ValidateLine(SaleLineInput line, string path, ErrorBag errors)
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
