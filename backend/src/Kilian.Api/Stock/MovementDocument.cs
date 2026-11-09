using System.Text.Json;

namespace Kilian.Api.Stock;

/// <summary>A delivery line's count at one destination location in a document (a count of 0 is a row, an empty field is none).</summary>
public sealed record DocumentCount(Guid LocationId, decimal Quantity);

/// <summary>One line of a <see cref="MovementDocument"/>; the line id is created by the client and stays the same across saves.</summary>
public sealed record DocumentLine(
    Guid Id,
    Guid ArticleId,
    Guid? LocationId,
    decimal? Quantity,
    EnteredAs? EnteredAs,
    decimal? BaseStock,
    IReadOnlyList<DocumentCount> Counts)
{
    /// <summary>A correction's stock after the change: <c>BaseStock + Quantity</c> (null when either is missing).</summary>
    public decimal? NewCount => BaseStock is { } stock && Quantity is { } change ? stock + change : null;
}

/// <summary>The parsed document and the field errors found while reading it (<see cref="MovementDocument.Parse"/>).</summary>
public sealed record ParsedDocument(MovementDocument Document, IReadOnlyDictionary<string, string[]> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>Which header fields of the movement differ from the document.</summary>
public sealed record HeaderDiff(bool Vendor, bool Locations, bool Reason, bool Source, bool Destination)
{
    public bool Any => Vendor || Locations || Reason || Source || Destination;
}

/// <summary>A line that exists in the draft and in the document with the same article and location, but different content.</summary>
public sealed record LineChange(StockMovementLine Stored, DocumentLine Updated);

/// <summary>
/// What a save changes (research R4): exactly the changed rows. A line whose article or location changes is a removed line and an
/// added line (so the unique index on article and location is never violated half way). <see cref="Moved"/> are lines whose content is
/// unchanged and only their position differs; they are written but not recorded in the history.
/// </summary>
public sealed record MovementDiff(
    HeaderDiff Header,
    IReadOnlyList<DocumentLine> Added,
    IReadOnlyList<StockMovementLine> Removed,
    IReadOnlyList<LineChange> Changed,
    IReadOnlyList<StockMovementLine> Moved,
    IReadOnlyDictionary<Guid, short> Positions)
{
    /// <summary>True when the save writes anything beyond the movement row.</summary>
    public bool HasChanges => Header.Any || Added.Count > 0 || Removed.Count > 0 || Changed.Count > 0 || Moved.Count > 0;

    /// <summary>True when the history gets an entry (a position-only change is not recorded).</summary>
    public bool HasHistoryChanges => Header.Any || Added.Count > 0 || Removed.Count > 0 || Changed.Count > 0;
}

/// <summary>
/// The body of <c>POST</c> and <c>PUT /api/stock-movements</c>: the complete draft (contract <c>StockMovementDocument</c>). Reading is
/// lenient and per type: fields the movement's type does not use are ignored. Validation returns the codes of data-model "Validation
/// codes"; checks against stored state (does the vendor exist, is the location active) belong to the endpoint.
/// <para>
/// Types are added by extending the three type switches (<see cref="IsSupported"/>, <see cref="ParseHeader"/>, <see cref="ParseLine"/>)
/// and <see cref="DiffHeader"/>; reading lines, the diff and the history work for every type.
/// </para>
/// </summary>
public sealed class MovementDocument
{
    public const int MaxLines = 500;
    public const int MaxLocations = 10;

    public MovementType Type { get; init; }

    public Guid? ReasonId { get; init; }

    public Guid? VendorId { get; init; }

    public IReadOnlyList<Guid> LocationIds { get; init; } = [];

    public Guid? SourceLocationId { get; init; }

    public Guid? DestinationLocationId { get; init; }

    public IReadOnlyList<DocumentLine> Lines { get; init; } = [];

    /// <summary>Whether documents of this type can be read and saved (all three types).</summary>
    public static bool IsSupported(MovementType type) => type is MovementType.Delivery or MovementType.Transfer or MovementType.Correction;

    /// <summary>The <c>type</c> of a create body; <c>null</c> when absent or not one of the names.</summary>
    public static MovementType? ParseType(JsonElement root) =>
        Find(root, "type") is { ValueKind: JsonValueKind.String } element
            ? element.GetString() switch
            {
                "delivery" => MovementType.Delivery,
                "transfer" => MovementType.Transfer,
                "correction" => MovementType.Correction,
                _ => null,
            }
            : null;

    /// <summary>
    /// Reads and validates a document of the given (already supported) type. At most one code per field; when there are too many lines
    /// only <c>lines: tooMany</c> is reported. <paramref name="maxLines"/> is <see cref="MaxLines"/>, or more for the revert draft of an
    /// inventory booking (the line count of the original, research R8).
    /// </summary>
    public static ParsedDocument Parse(JsonElement root, MovementType type, int maxLines = MaxLines)
    {
        var errors = new Dictionary<string, string[]>();
        var header = ParseHeader(root, type, errors);

        var lines = new List<DocumentLine>();
        if (Find(root, "lines") is not { ValueKind: JsonValueKind.Array } linesElement)
        {
            errors["lines"] = ["required"];
        }
        else if (linesElement.GetArrayLength() > maxLines)
        {
            errors["lines"] = ["tooMany"];
        }
        else
        {
            var ids = new HashSet<Guid>();
            var articles = new HashSet<(Guid Article, Guid? Location)>();
            var index = 0;
            foreach (var element in linesElement.EnumerateArray())
            {
                if (ParseLine(element, type, index, header.LocationIds, errors) is { } line)
                {
                    if (!ids.Add(line.Id))
                    {
                        errors[$"lines[{index}].id"] = ["invalidLine"];
                    }

                    if (!articles.Add((line.ArticleId, line.LocationId)))
                    {
                        errors[$"lines[{index}].articleId"] = ["duplicate"];
                    }

                    lines.Add(line);
                }

                index++;
            }
        }

        return new ParsedDocument(
            new MovementDocument
            {
                Type = type,
                ReasonId = header.ReasonId,
                VendorId = header.VendorId,
                LocationIds = header.LocationIds,
                SourceLocationId = header.SourceLocationId,
                DestinationLocationId = header.DestinationLocationId,
                Lines = lines,
            },
            errors);
    }

    private sealed record Header(
        Guid? ReasonId,
        Guid? VendorId,
        IReadOnlyList<Guid> LocationIds,
        Guid? SourceLocationId,
        Guid? DestinationLocationId);

    /// <summary>The header fields the type uses. A value that is not a GUID counts as <c>notFound</c>, like an unknown id.</summary>
    private static Header ParseHeader(JsonElement root, MovementType type, Dictionary<string, string[]> errors)
    {
        switch (type)
        {
            case MovementType.Delivery:
                var vendorId = ParseOptionalGuid(root, "vendorId", errors);
                var locations = new List<Guid>();
                if (Find(root, "locationIds") is { ValueKind: JsonValueKind.Array } array)
                {
                    if (array.GetArrayLength() > MaxLocations)
                    {
                        errors["locationIds"] = ["tooMany"];
                    }
                    else
                    {
                        foreach (var element in array.EnumerateArray())
                        {
                            if (element.ValueKind == JsonValueKind.String && Guid.TryParse(element.GetString(), out var id))
                            {
                                if (locations.Contains(id))
                                {
                                    errors["locationIds"] = ["duplicate"];
                                }

                                locations.Add(id);
                            }
                            else
                            {
                                errors["locationIds"] = ["notFound"];
                            }
                        }
                    }
                }

                return new Header(null, vendorId, locations, null, null);
            case MovementType.Transfer:
                var source = ParseOptionalGuid(root, "sourceLocationId", errors);
                var destination = ParseOptionalGuid(root, "destinationLocationId", errors);
                if (source is not null && source == destination)
                {
                    errors["destinationLocationId"] = ["sameAsSource"];
                }

                return new Header(null, null, [], source, destination);
            case MovementType.Correction:
                return new Header(ParseOptionalGuid(root, "reasonId", errors), null, [], null, null);
            default:
                throw new NotSupportedException($"Documents of type {type} are not supported yet.");
        }
    }

    private static Guid? ParseOptionalGuid(JsonElement root, string name, Dictionary<string, string[]> errors)
    {
        switch (Find(root, name))
        {
            case null or { ValueKind: JsonValueKind.Null }:
                return null;
            case { ValueKind: JsonValueKind.String } element when Guid.TryParse(element.GetString(), out var id):
                return id;
            default:
                errors[name] = ["notFound"];
                return null;
        }
    }

    /// <summary>Reads one line; <c>null</c> (with errors) when the line cannot be used at all.</summary>
    private static DocumentLine? ParseLine(JsonElement element, MovementType type, int index, IReadOnlyList<Guid> locationIds, Dictionary<string, string[]> errors)
    {
        var path = $"lines[{index}]";
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors[path] = ["invalidLine"];
            return null;
        }

        var failed = false;
        if (!TryGuid(element, "id", out var id) || id == Guid.Empty)
        {
            errors[$"{path}.id"] = ["invalidLine"];
            failed = true;
        }

        if (!TryGuid(element, "articleId", out var articleId))
        {
            errors[$"{path}.articleId"] = ["required"];
            failed = true;
        }

        if (failed)
        {
            return null;
        }

        switch (type)
        {
            case MovementType.Delivery:
                return new DocumentLine(id, articleId, null, null, null, null, ParseCounts(element, path, locationIds, errors));
            case MovementType.Transfer:
                return new DocumentLine(id, articleId, null, ParseQuantity(element, path, QuantityRule.Positive, errors), null, null, []);
            case MovementType.Correction:
                return ParseCorrectionLine(element, id, articleId, path, errors);
            default:
                throw new NotSupportedException($"Lines of type {type} are not supported yet.");
        }
    }

    /// <summary>
    /// A correction line: the location (required), the signed change, how it was entered and the stock it was entered against. A line
    /// with a change must say how it was entered; a new count needs the base stock (its <c>NewCount</c> is computed from it).
    /// </summary>
    private static DocumentLine ParseCorrectionLine(JsonElement element, Guid id, Guid articleId, string path, Dictionary<string, string[]> errors)
    {
        Guid? location = null;
        switch (Find(element, "locationId"))
        {
            case null or { ValueKind: JsonValueKind.Null }:
                errors[$"{path}.locationId"] = ["required"];
                break;
            case { ValueKind: JsonValueKind.String } locationElement when Guid.TryParse(locationElement.GetString(), out var parsed):
                location = parsed;
                break;
            default:
                errors[$"{path}.locationId"] = ["notFound"];
                break;
        }

        var change = ParseQuantity(element, path, QuantityRule.Signed, errors);
        var hasChange = Find(element, "quantity") is { ValueKind: not JsonValueKind.Null };
        var enteredAs = ParseEnteredAs(element, path, hasChange, errors);
        var baseStock = ParseBaseStock(element, path, enteredAs == EnteredAs.NewCount, errors);
        return new DocumentLine(id, articleId, location, change, enteredAs, baseStock, []);
    }

    /// <summary>A line's quantity: <c>null</c> (no value yet) or a number that passes the rule; a broken one is reported and read as <c>null</c>.</summary>
    private static decimal? ParseQuantity(JsonElement line, string path, QuantityRule rule, Dictionary<string, string[]> errors)
    {
        if (Find(line, "quantity") is null or { ValueKind: JsonValueKind.Null })
        {
            return null;
        }

        var quantity = Quantity.Parse(Find(line, "quantity")!.Value, rule);
        if (quantity.Error is { } error)
        {
            errors[$"{path}.quantity"] = [error];
            return null;
        }

        return quantity.Value;
    }

    private static EnteredAs? ParseEnteredAs(JsonElement line, string path, bool hasChange, Dictionary<string, string[]> errors)
    {
        switch (Find(line, "enteredAs"))
        {
            case null or { ValueKind: JsonValueKind.Null }:
                if (hasChange)
                {
                    errors[$"{path}.enteredAs"] = ["required"];
                }

                return null;
            case { ValueKind: JsonValueKind.String } element when element.GetString() == "change":
                return EnteredAs.Change;
            case { ValueKind: JsonValueKind.String } element when element.GetString() == "newCount":
                return EnteredAs.NewCount;
            default:
                errors[$"{path}.enteredAs"] = ["invalidValue"];
                return null;
        }
    }

    /// <summary>The stock a correction line was entered against: a number with at most three decimals; required for a new count.</summary>
    private static decimal? ParseBaseStock(JsonElement line, string path, bool required, Dictionary<string, string[]> errors)
    {
        switch (Find(line, "baseStock"))
        {
            case null or { ValueKind: JsonValueKind.Null }:
                if (required)
                {
                    errors[$"{path}.baseStock"] = ["required"];
                }

                return null;
            case { ValueKind: JsonValueKind.Number } element when element.TryGetDecimal(out var value):
                if (decimal.Round(value, 3) != value)
                {
                    errors[$"{path}.baseStock"] = ["tooManyDecimals"];
                    return null;
                }

                return value;
            default:
                errors[$"{path}.baseStock"] = ["invalidNumber"];
                return null;
        }
    }

    /// <summary>
    /// The counts of a delivery line: each for a location of the delivery, once, with a quantity from 0 up. A <c>null</c> quantity is an
    /// empty field and no row.
    /// </summary>
    private static List<DocumentCount> ParseCounts(JsonElement line, string path, IReadOnlyList<Guid> locationIds, Dictionary<string, string[]> errors)
    {
        var counts = new List<DocumentCount>();
        if (Find(line, "counts") is not { ValueKind: JsonValueKind.Array } array)
        {
            return counts;
        }

        var seen = new HashSet<Guid>();
        var index = 0;
        foreach (var element in array.EnumerateArray())
        {
            var countPath = $"{path}.counts[{index++}]";
            if (element.ValueKind != JsonValueKind.Object)
            {
                errors[$"{countPath}.locationId"] = ["required"];
                continue;
            }

            Guid? locationId = null;
            if (Find(element, "locationId") is { ValueKind: JsonValueKind.String } locationElement && Guid.TryParse(locationElement.GetString(), out var parsed))
            {
                locationId = parsed;
                if (!locationIds.Contains(parsed))
                {
                    errors[$"{countPath}.locationId"] = ["notInMovement"];
                }
                else if (!seen.Add(parsed))
                {
                    errors[$"{countPath}.locationId"] = ["duplicate"];
                }
            }
            else
            {
                errors[$"{countPath}.locationId"] = ["required"];
            }

            var quantityElement = Find(element, "quantity");
            if (quantityElement is null or { ValueKind: JsonValueKind.Null })
            {
                continue;
            }

            var quantity = Quantity.Parse(quantityElement.Value, QuantityRule.NonNegative);
            if (quantity.Error is { } error)
            {
                errors[$"{countPath}.quantity"] = [error];
            }
            else if (locationId is { } location)
            {
                counts.Add(new DocumentCount(location, quantity.Value!.Value));
            }
        }

        return counts;
    }

    /// <summary>
    /// What this document changes in the stored draft (which must have its lines, their counts and its locations loaded), matched by
    /// line id.
    /// </summary>
    public MovementDiff Diff(StockMovement stored)
    {
        var positions = new Dictionary<Guid, short>();
        for (var i = 0; i < Lines.Count; i++)
        {
            positions[Lines[i].Id] = (short)i;
        }

        var storedById = stored.Lines.ToDictionary(l => l.Id);
        var added = new List<DocumentLine>();
        var removed = new List<StockMovementLine>();
        var changed = new List<LineChange>();
        var moved = new List<StockMovementLine>();

        foreach (var line in Lines)
        {
            if (!storedById.TryGetValue(line.Id, out var existing))
            {
                added.Add(line);
            }
            else if (existing.ArticleId != line.ArticleId || existing.LocationId != line.LocationId)
            {
                removed.Add(existing);
                added.Add(line);
            }
            else if (ContentDiffers(existing, line))
            {
                changed.Add(new LineChange(existing, line));
            }
            else if (existing.Position != positions[line.Id])
            {
                moved.Add(existing);
            }
        }

        var kept = Lines.Select(l => l.Id).ToHashSet();
        removed.AddRange(stored.Lines.Where(l => !kept.Contains(l.Id)).OrderBy(l => l.Position));
        return new MovementDiff(DiffHeader(stored), added, removed, changed, moved, positions);
    }

    private HeaderDiff DiffHeader(StockMovement stored)
    {
        switch (Type)
        {
            case MovementType.Delivery:
                var storedLocations = stored.Locations.OrderBy(l => l.Position).Select(l => l.LocationId);
                return new HeaderDiff(
                    Vendor: stored.VendorId != VendorId,
                    Locations: !storedLocations.SequenceEqual(LocationIds),
                    Reason: false,
                    Source: false,
                    Destination: false);
            case MovementType.Transfer:
                return new HeaderDiff(
                    Vendor: false,
                    Locations: false,
                    Reason: false,
                    Source: stored.SourceLocationId != SourceLocationId,
                    Destination: stored.DestinationLocationId != DestinationLocationId);
            case MovementType.Correction:
                return new HeaderDiff(
                    Vendor: false,
                    Locations: false,
                    // A revert draft's reason is "Storno" and cannot be changed: a reasonId in a later save is ignored (research R7).
                    Reason: stored.RevertsMovementId is null && stored.ReasonId != ReasonId,
                    Source: false,
                    Destination: false);
            default:
                throw new NotSupportedException($"Documents of type {Type} are not supported yet.");
        }
    }

    private static bool ContentDiffers(StockMovementLine stored, DocumentLine line)
    {
        if (stored.Quantity != line.Quantity || stored.EnteredAs != line.EnteredAs || stored.BaseStock != line.BaseStock)
        {
            return true;
        }

        if (stored.Counts.Count != line.Counts.Count)
        {
            return true;
        }

        var storedCounts = stored.Counts.ToDictionary(c => c.LocationId, c => c.Quantity);
        return line.Counts.Any(c => !storedCounts.TryGetValue(c.LocationId, out var quantity) || quantity != c.Quantity);
    }

    private static bool TryGuid(JsonElement root, string name, out Guid id)
    {
        id = default;
        return Find(root, name) is { ValueKind: JsonValueKind.String } element && Guid.TryParse(element.GetString(), out id);
    }

    private static JsonElement? Find(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        JsonElement? found = null;
        foreach (var property in root.EnumerateObject())
        {
            if (property.NameEquals(name))
            {
                found = property.Value;
            }
        }

        return found;
    }
}
