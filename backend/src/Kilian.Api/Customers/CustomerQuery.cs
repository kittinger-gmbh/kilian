using System.Text.Json;
using Kilian.Api.Hosting;

namespace Kilian.Api.Customers;

/// <summary>
/// The <c>CustomerQuery</c> schema: the body of <c>POST /api/customers/query</c> (FR-002–FR-004, research R8). Filters travel in the body,
/// never in the URL. Every text filter is a case-insensitive substring; a filter that is set must match (AND). The sort columns are the
/// ones of the list. Read by hand (see <see cref="JsonBody"/>); <see cref="From"/> is lenient, <see cref="Validate"/> names the errors.
/// </summary>
/// <param name="DiscountLevel">A level id, or <c>none</c> for customers without a level.</param>
public sealed record CustomerQuery(
    string? Name = null,
    string? Address = null,
    string? Email = null,
    string? Phone = null,
    string? CardNumber = null,
    string? DiscountLevel = null,
    bool IncludeInactive = false,
    string Sort = "name",
    string Direction = "asc",
    int Page = 1)
{
    public const int PageSize = 50;

    public const string NoDiscountLevel = "none";

    private static readonly string[] Sorts = ["name", "address", "email", "phone", "discountLevel", "cardNumber"];

    private static readonly string[] Directions = ["asc", "desc"];

    /// <summary>
    /// Reads the body. A property of the wrong type counts as absent (the default applies), except <c>page</c>, which becomes <c>0</c> so
    /// that <see cref="Validate"/> reports it.
    /// </summary>
    public static CustomerQuery From(JsonElement root) =>
        new(
            Name: Clean(JsonBody.GetString(root, "name")),
            Address: Clean(JsonBody.GetString(root, "address")),
            Email: Clean(JsonBody.GetString(root, "email")),
            Phone: Clean(JsonBody.GetString(root, "phone")),
            CardNumber: Clean(JsonBody.GetString(root, "cardNumber")),
            DiscountLevel: Clean(JsonBody.GetString(root, "discountLevel")),
            IncludeInactive: JsonBody.GetBoolean(root, "includeInactive") ?? false,
            Sort: JsonBody.GetString(root, "sort") ?? "name",
            Direction: JsonBody.GetString(root, "direction") ?? "asc",
            Page: PageOf(root));

    /// <summary>The field errors (field to codes); empty when the query is valid.</summary>
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        Length(Name, 100, "name", errors);
        Length(Address, 150, "address", errors);
        Length(Email, 254, "email", errors);
        Length(Phone, 40, "phone", errors);
        Length(CardNumber, 20, "cardNumber", errors);
        if (DiscountLevel is not null && DiscountLevel != NoDiscountLevel && !Guid.TryParse(DiscountLevel, out _))
        {
            errors["discountLevel"] = ["notFound"];
        }

        if (!Sorts.Contains(Sort, StringComparer.Ordinal))
        {
            errors["sort"] = ["invalid"];
        }

        if (!Directions.Contains(Direction, StringComparer.Ordinal))
        {
            errors["direction"] = ["invalid"];
        }

        if (Page < 1)
        {
            errors["page"] = ["invalid"];
        }

        return errors;
    }

    /// <summary>Trimmed; blank is <c>null</c>.</summary>
    internal static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static int PageOf(JsonElement root)
    {
        if (!root.TryGetProperty("page", out var page) || page.ValueKind == JsonValueKind.Null)
        {
            return 1;
        }

        return page.ValueKind == JsonValueKind.Number && page.TryGetInt32(out var number) ? number : 0;
    }

    private static void Length(string? value, int max, string field, IDictionary<string, string[]> errors)
    {
        if (value is not null && value.Length > max)
        {
            errors[field] = ["tooLong"];
        }
    }
}

/// <summary>The <c>CustomerPage</c> schema: one page of the list (50 rows), the total of the filters and of the shown status set.</summary>
public sealed record CustomerPage(IReadOnlyList<CustomerSummary> Items, int Page, int PageSize, int Total, int TotalAll);

/// <summary>
/// The <c>DuplicateMatch</c> schema: a possible duplicate. The address is part of it because the address match is judged on it; no email
/// and no phone (FR-008).
/// </summary>
public sealed record DuplicateMatch(Guid Id, string DisplayName, string? Plz, string? Place, string? Street, string? HouseNumber);

/// <summary>The duplicate warning: up to 5 matches by name and place, and up to 5 by address. Never blocks a save.</summary>
public sealed record DuplicateResult(IReadOnlyList<DuplicateMatch> ByName, IReadOnlyList<DuplicateMatch> ByAddress);

/// <summary>
/// The <c>DuplicateQuery</c> schema: the body of <c>POST /api/customers/duplicates</c> (research R10). <see cref="Id"/> is the customer being
/// edited and is excluded from the matches. Read leniently: the endpoint has no validation answer.
/// </summary>
public sealed record DuplicateQuery(
    Guid? Id,
    string? FirstName,
    string? LastName,
    string? Street,
    string? HouseNumber,
    string? Plz,
    string? Place)
{
    public static DuplicateQuery From(JsonElement root) =>
        new(
            Guid.TryParse(JsonBody.GetString(root, "id"), out var id) ? id : null,
            CustomerQuery.Clean(JsonBody.GetString(root, "firstName")),
            CustomerQuery.Clean(JsonBody.GetString(root, "lastName")),
            CustomerQuery.Clean(JsonBody.GetString(root, "street")),
            CustomerQuery.Clean(JsonBody.GetString(root, "houseNumber")),
            CustomerQuery.Clean(JsonBody.GetString(root, "plz")),
            CustomerQuery.Clean(JsonBody.GetString(root, "place")));
}
