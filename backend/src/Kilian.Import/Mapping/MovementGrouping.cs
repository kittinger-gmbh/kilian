using System.Globalization;
using Kilian.Api.Stock;
using Kilian.Import.Checks;

namespace Kilian.Import.Mapping;

/// <summary>A count of a delivery line at its destination location.</summary>
/// <param name="LocationId">The new id of the location.</param>
/// <param name="Quantity">The count, positive.</param>
public sealed record PlannedCount(Guid LocationId, decimal Quantity);

/// <summary>
/// A line of a planned movement, one per (article, location) after summing (research R8).
/// Delivery lines carry <see cref="Counts"/> (one count, at the delivery's location) and no <see cref="Quantity"/>. Transfer lines carry
/// <see cref="Quantity"/> only. Correction lines carry <see cref="LocationId"/>, the signed <see cref="Quantity"/> and
/// <see cref="BaseStock"/>, the running stock of that pair before this movement.
/// </summary>
/// <param name="ArticleId">The new id of the surviving article.</param>
/// <param name="ArticleOldId">The old id of the surviving article.</param>
/// <param name="ArticleName">The name of the surviving article (the name the line shows).</param>
/// <param name="LocationId">The location of a correction line; null otherwise.</param>
/// <param name="Quantity">The transfer quantity or the signed correction change; null for deliveries.</param>
/// <param name="BaseStock">The stock of the pair before the movement (correction lines); null otherwise.</param>
/// <param name="Counts">The count of a delivery line; empty otherwise.</param>
public sealed record PlannedLine(
    Guid ArticleId,
    int ArticleOldId,
    string ArticleName,
    Guid? LocationId,
    decimal? Quantity,
    decimal? BaseStock,
    IReadOnlyList<PlannedCount> Counts);

/// <summary>
/// One kilian movement to create, grouped from old rows (research R8, FR-017). Every movement is finalized by the writer; the header
/// fields follow the database rules: a delivery has its locations (<see cref="Locations"/>) and a vendor, a transfer its source and
/// destination, a correction neither vendor nor header locations.
/// </summary>
/// <param name="Id">The id, <c>Guid.CreateVersion7(OccurredAt)</c>.</param>
/// <param name="Type">The kilian movement type.</param>
/// <param name="Reason">The reason, as the writer maps it to a fixed id or the legacy correction reason.</param>
/// <param name="VendorId">The vendor of a delivery (the merged vendor of its articles); null otherwise.</param>
/// <param name="Locations">The destination of a delivery; empty otherwise.</param>
/// <param name="SourceLocationId">The source of a transfer; null otherwise.</param>
/// <param name="DestinationLocationId">The destination of a transfer; null otherwise.</param>
/// <param name="OccurredAt">The old time as UTC (<see cref="LegacyTime.ToUtc"/>); the creation and finalization time.</param>
/// <param name="Lines">The lines, at most 500, ordered by article name.</param>
/// <param name="RowIds">The old <c>stockID</c>s the movement carries, ascending (for the report and tests).</param>
public sealed record PlannedMovement(
    Guid Id,
    MovementType Type,
    MovementReasonKey Reason,
    Guid? VendorId,
    IReadOnlyList<Guid> Locations,
    Guid? SourceLocationId,
    Guid? DestinationLocationId,
    DateTimeOffset OccurredAt,
    IReadOnlyList<PlannedLine> Lines,
    IReadOnlyList<int> RowIds);

/// <summary>The planned movements in order, and how many groups were skipped because nothing was left in them.</summary>
/// <param name="Movements">The movements, ordered by <see cref="PlannedMovement.OccurredAt"/>, then by the lowest old row id.</param>
/// <param name="EmptyGroups">Groups without any line left after summing and dropping zero corrections (counted, not imported).</param>
public sealed record MovementGroupingResult(IReadOnlyList<PlannedMovement> Movements, int EmptyGroups);

/// <summary>
/// Groups the carried-over old rows into kilian movements (research R8, FR-017) and replays them for <see cref="PlannedLine.BaseStock"/>.
/// Only rows that are not <see cref="MovementRowKind.Skipped"/> are grouped.
/// </summary>
/// <remarks>
/// Contract for the implementation (task T044):
/// <list type="bullet">
/// <item>Group key: kind (delivery, transfer, correction), reason, normalised source and destination, the vendor of the article for
/// deliveries (the merged vendor, see <see cref="PlannedArticle.VendorId"/>), the old timestamp truncated to the second, the comment
/// (null equals null) and the old user. Rows of one key form one group.</item>
/// <item>Deliveries are split per vendor: a group with articles of two vendors gives two movements (a delivery has one vendor).</item>
/// <item>Within a group the lines of the same (article, location) are summed, using the surviving article (<see cref="MasterDataPlan.ArticleIdByOldId"/>).
/// A correction line whose sum is 0 is dropped. A group without lines is skipped and counted in <see cref="MovementGroupingResult.EmptyGroups"/>.</item>
/// <item>A group with more than <see cref="MaxLines"/> lines is split into chunks of at most <see cref="MaxLines"/>, ordered by article name;
/// every chunk is a movement with the same group key and time and its own id.</item>
/// <item><see cref="PlannedMovement.OccurredAt"/> is <see cref="LegacyTime.ToUtc"/> of the truncated timestamp. The id is
/// <c>Guid.CreateVersion7(OccurredAt)</c>.</item>
/// <item>Replay: all movements are applied in the order of OccurredAt, then of the lowest old row id, with the stock effects of
/// <see cref="MovementClassifier.Effects"/> per (new article id, new location id). A correction line's <see cref="PlannedLine.BaseStock"/>
/// is the stock of its pair before its movement is applied.</item>
/// <item>Adds one <c>movementRowsSkipped</c> warning when any row was skipped by the classification or any group was empty, with the
/// counts per reason (amount NULL, amount 0, same place, bookkeeping only, empty group).</item>
/// </list>
/// </remarks>
public static class MovementGrouping
{
    /// <summary>The most lines one movement may hold (kilian's limit, <see cref="MovementDocument.MaxLines"/>).</summary>
    public const int MaxLines = MovementDocument.MaxLines;

    /// <summary>Groups the classified rows into planned movements.</summary>
    /// <param name="rows">All classified rows; skipped rows are counted, not grouped.</param>
    /// <param name="plan">The master data plan: the new ids of articles, vendors and locations.</param>
    /// <param name="findings">Receives the <c>movementRowsSkipped</c> warning.</param>
    /// <param name="skipUnplanned">
    /// True for the preview of a blocked run: rows of articles that are not in the plan (blocked articles) are left out instead of failing.
    /// </param>
    /// <returns>The movements and the count of empty groups.</returns>
    /// <exception cref="InvalidOperationException">A row refers to an article that is not in the plan.</exception>
    public static MovementGroupingResult Group(
        IReadOnlyList<MovementRowClass> rows,
        MasterDataPlan plan,
        Findings findings,
        bool skipUnplanned = false)
    {
        var articleById = plan.Articles.ToDictionary(article => article.Id);
        var skipped = new Dictionary<SkipReason, int>();
        var groups = new Dictionary<GroupKey, List<MovementRowClass>>();

        foreach (var row in rows)
        {
            if (row.Kind == MovementRowKind.Skipped)
            {
                skipped[row.Skip!.Value] = skipped.GetValueOrDefault(row.Skip!.Value) + 1;
                continue;
            }

            if (!plan.ArticleIdByOldId.TryGetValue(row.Row.ArticleOldId, out var articleId))
            {
                if (skipUnplanned)
                {
                    continue;
                }

                throw new InvalidOperationException($"Die Lagerbewegung {row.Row.OldId} gehört zum Artikel {row.Row.ArticleOldId}, der nicht übernommen wird.");
            }

            var vendor = row.Kind == MovementRowKind.Delivery ? articleById[articleId].VendorId : (Guid?)null;
            var key = new GroupKey(
                row.Kind,
                row.Reason!.Value,
                row.FromOldId!.Value,
                row.ToOldId!.Value,
                vendor,
                Truncate(row.Row.Timestamp),
                row.Row.Comment,
                row.Row.User);
            if (!groups.TryGetValue(key, out var members))
            {
                members = [];
                groups[key] = members;
            }

            members.Add(row);
        }

        var emptyGroups = 0;
        var unplayed = new List<Unplayed>();
        foreach (var (key, members) in groups)
        {
            var before = unplayed.Count;
            Plan(key, members, plan, articleById, unplayed);
            if (unplayed.Count == before)
            {
                emptyGroups++;
            }
        }

        var movements = Replay(unplayed);
        AddFinding(findings, skipped, emptyGroups);
        return new MovementGroupingResult(movements, emptyGroups);
    }

    private static DateTime Truncate(DateTime value) => new(value.Ticks - (value.Ticks % TimeSpan.TicksPerSecond));

    /// <summary>Sums the rows of one group into lines and adds the chunks of at most <see cref="MaxLines"/> lines.</summary>
    private static void Plan(
        GroupKey key,
        List<MovementRowClass> members,
        MasterDataPlan plan,
        Dictionary<Guid, PlannedArticle> articleById,
        List<Unplayed> output)
    {
        var sums = new Dictionary<(Guid Article, Guid? Location), Sum>();
        foreach (var row in members)
        {
            var article = plan.ArticleIdByOldId[row.Row.ArticleOldId];
            Guid? location = key.Kind == MovementRowKind.Transfer ? null : plan.LocationIdByOldId[row.PlaceOldId!.Value];
            if (!sums.TryGetValue((article, location), out var sum))
            {
                sum = new Sum();
                sums[(article, location)] = sum;
            }

            sum.Quantity += row.Quantity!.Value;
            sum.RowIds.Add(row.Row.OldId);
        }

        var lines = sums
            .Where(pair => key.Kind != MovementRowKind.Correction || pair.Value.Quantity != 0m)
            .Select(pair => (Article: articleById[pair.Key.Article], pair.Key.Location, pair.Value))
            .OrderBy(item => item.Article.Name, StringComparer.Ordinal)
            .ThenBy(item => item.Article.SurvivorOldId)
            .ThenBy(item => item.Location)
            .ToList();

        var occurredAt = LegacyTime.ToUtc(key.Timestamp);
        var source = key.Kind == MovementRowKind.Transfer ? plan.LocationIdByOldId[key.From] : (Guid?)null;
        var destination = key.Kind == MovementRowKind.Transfer ? plan.LocationIdByOldId[key.To] : (Guid?)null;
        var deliveryLocation = key.Kind == MovementRowKind.Delivery ? plan.LocationIdByOldId[key.To] : (Guid?)null;

        foreach (var chunk in lines.Chunk(MaxLines))
        {
            var plannedLines = chunk.Select(item => key.Kind switch
            {
                MovementRowKind.Delivery => new PlannedLine(
                    item.Article.Id,
                    item.Article.SurvivorOldId,
                    item.Article.Name,
                    null,
                    null,
                    null,
                    [new PlannedCount(deliveryLocation!.Value, item.Value.Quantity)]),
                MovementRowKind.Transfer => new PlannedLine(
                    item.Article.Id, item.Article.SurvivorOldId, item.Article.Name, null, item.Value.Quantity, null, []),
                _ => new PlannedLine(
                    item.Article.Id, item.Article.SurvivorOldId, item.Article.Name, item.Location, item.Value.Quantity, 0m, []),
            }).ToList();

            var rowIds = chunk.SelectMany(item => item.Value.RowIds).Order().ToList();
            var movement = new PlannedMovement(
                Guid.CreateVersion7(occurredAt),
                key.Kind switch
                {
                    MovementRowKind.Delivery => MovementType.Delivery,
                    MovementRowKind.Transfer => MovementType.Transfer,
                    _ => MovementType.Correction,
                },
                key.Reason,
                key.Vendor,
                deliveryLocation is { } location ? [location] : [],
                source,
                destination,
                occurredAt,
                plannedLines,
                rowIds);
            output.Add(new Unplayed(movement, rowIds[0]));
        }
    }

    /// <summary>Applies the movements in time order and gives each correction line the stock of its pair before the movement.</summary>
    private static List<PlannedMovement> Replay(List<Unplayed> unplayed)
    {
        var stock = new Dictionary<(Guid Article, Guid Location), decimal>();
        var result = new List<PlannedMovement>(unplayed.Count);
        foreach (var (movement, _) in unplayed.OrderBy(item => item.Movement.OccurredAt).ThenBy(item => item.FirstRowId))
        {
            switch (movement.Type)
            {
                case MovementType.Delivery:
                    foreach (var line in movement.Lines)
                    {
                        Add(stock, line.ArticleId, line.Counts[0].LocationId, line.Counts[0].Quantity);
                    }

                    result.Add(movement);
                    break;
                case MovementType.Transfer:
                    foreach (var line in movement.Lines)
                    {
                        Add(stock, line.ArticleId, movement.SourceLocationId!.Value, -line.Quantity!.Value);
                        Add(stock, line.ArticleId, movement.DestinationLocationId!.Value, line.Quantity.Value);
                    }

                    result.Add(movement);
                    break;
                default:
                    var lines = new List<PlannedLine>(movement.Lines.Count);
                    foreach (var line in movement.Lines)
                    {
                        var pair = (line.ArticleId, line.LocationId!.Value);
                        lines.Add(line with { BaseStock = stock.GetValueOrDefault(pair) });
                        Add(stock, line.ArticleId, line.LocationId.Value, line.Quantity!.Value);
                    }

                    result.Add(movement with { Lines = lines });
                    break;
            }
        }

        return result;
    }

    private static void Add(Dictionary<(Guid Article, Guid Location), decimal> stock, Guid article, Guid location, decimal delta) =>
        stock[(article, location)] = stock.GetValueOrDefault((article, location)) + delta;

    private static void AddFinding(Findings findings, Dictionary<SkipReason, int> skipped, int emptyGroups)
    {
        var parts = new List<string>();
        void Count(SkipReason reason, string text)
        {
            if (skipped.GetValueOrDefault(reason) is > 0 and var count)
            {
                parts.Add($"{count} {text}");
            }
        }

        Count(SkipReason.NoAmount, "ohne Menge");
        Count(SkipReason.ZeroAmount, "mit Menge 0");
        Count(SkipReason.SamePlace, "mit gleichem Ort");
        Count(SkipReason.BookkeepingOnly, "nur zwischen Buchungsorten");
        if (emptyGroups > 0)
        {
            parts.Add($"{emptyGroups} leere Gruppen");
        }

        if (parts.Count == 0)
        {
            return;
        }

        var total = skipped.Values.Sum() + emptyGroups;
        findings.Add(new Finding(
            FindingSeverity.Warning,
            "movementRowsSkipped",
            [],
            null,
            total.ToString(CultureInfo.InvariantCulture),
            "Nicht übernommene Lagerbewegungen: " + string.Join(", ", parts) + "."));
    }

    private sealed record GroupKey(
        MovementRowKind Kind,
        MovementReasonKey Reason,
        int From,
        int To,
        Guid? Vendor,
        DateTime Timestamp,
        string? Comment,
        string? User);

    private sealed class Sum
    {
        public decimal Quantity { get; set; }

        public List<int> RowIds { get; } = [];
    }

    private sealed record Unplayed(PlannedMovement Movement, int FirstRowId);
}
