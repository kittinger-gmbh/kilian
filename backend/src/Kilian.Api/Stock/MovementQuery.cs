using System.Globalization;

namespace Kilian.Api.Stock;

/// <summary>
/// The typed criteria of <c>GET /api/stock-movements</c> (research R11). <see cref="Status"/> is <c>all</c>, <c>open</c> or
/// <c>finalized</c>; the other criteria apply to both sections. They mirror the Von/Nach columns of the list:
/// <see cref="FromLocationId"/> matches a transfer source or a correction location whose line decreases stock,
/// <see cref="FromVendorId"/> the vendor of a delivery, <see cref="ToLocationId"/> a delivery location, a transfer destination
/// or a correction location whose line increases stock.
/// </summary>
public sealed record MovementCriteria(
    string Status,
    MovementType? Type,
    Guid? ReasonId,
    Guid? FromLocationId,
    Guid? FromVendorId,
    Guid? ToLocationId,
    int Page);

/// <summary>
/// The query string of the movement list, parsed once into <see cref="Criteria"/>. Invalid values give field errors in
/// <see cref="Errors"/> and the endpoint answers 400 with them. Field errors: <c>status</c>, <c>type</c>, <c>reasonId</c>,
/// <c>fromLocationId</c>, <c>fromVendorId</c>, <c>toLocationId</c> <c>invalidValue</c> (also <c>fromVendorId</c> next to
/// <c>fromLocationId</c>: a movement has one origin); <c>page</c> <c>invalidNumber</c> (not a whole number) or <c>outOfRange</c>
/// (below 1). An absent or blank parameter counts as absent.
/// </summary>
public sealed record MovementQuery(MovementCriteria Criteria, IReadOnlyDictionary<string, string[]> Errors)
{
    public bool IsValid => Errors.Count == 0;

    /// <summary>Parses the query string; never throws.</summary>
    public static MovementQuery Parse(IQueryCollection query)
    {
        var errors = new Dictionary<string, string[]>();

        var status = Text(query, "status") ?? "all";
        if (status is not ("all" or "open" or "finalized"))
        {
            errors["status"] = ["invalidValue"];
            status = "all";
        }

        MovementType? type = null;
        switch (Text(query, "type"))
        {
            case null:
                break;
            case "delivery":
                type = MovementType.Delivery;
                break;
            case "transfer":
                type = MovementType.Transfer;
                break;
            case "correction":
                type = MovementType.Correction;
                break;
            case "sale":
                type = MovementType.Sale;
                break;
            default:
                errors["type"] = ["invalidValue"];
                break;
        }

        var reasonId = ParseGuid(query, "reasonId", errors);
        var fromLocationId = ParseGuid(query, "fromLocationId", errors);
        var fromVendorId = ParseGuid(query, "fromVendorId", errors);
        var toLocationId = ParseGuid(query, "toLocationId", errors);
        if (fromLocationId is not null && fromVendorId is not null)
        {
            errors["fromVendorId"] = ["invalidValue"];
        }

        var page = 1;
        if (Text(query, "page") is { } pageText)
        {
            if (!int.TryParse(pageText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out page))
            {
                errors["page"] = ["invalidNumber"];
                page = 1;
            }
            else if (page < 1)
            {
                errors["page"] = ["outOfRange"];
                page = 1;
            }
        }

        return new MovementQuery(new MovementCriteria(status, type, reasonId, fromLocationId, fromVendorId, toLocationId, page), errors);
    }

    /// <summary>The trimmed value, or <c>null</c> when absent or blank.</summary>
    private static string? Text(IQueryCollection query, string key) =>
        query.TryGetValue(key, out var values) && values.FirstOrDefault()?.Trim() is { Length: > 0 } text ? text : null;

    private static Guid? ParseGuid(IQueryCollection query, string key, Dictionary<string, string[]> errors)
    {
        if (Text(query, key) is not { } text)
        {
            return null;
        }

        if (Guid.TryParse(text, out var id))
        {
            return id;
        }

        errors[key] = ["invalidValue"];
        return null;
    }
}
