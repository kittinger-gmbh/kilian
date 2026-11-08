// Pure functions of the booking of a closed run (feature 006, US6, research R8 and R9, data-model "Derived values"). Namespace Kilian.Api.Inventory.
// Implemented in T067; the tests in backend/tests/Kilian.Api.UnitTests/Inventory/InventoryBookingTests.cs pin this API and stay red until then.
//
//   public static class InventoryBooking
//   {
//       // One frozen line per evaluated row, also for rows without a difference (R9). Change = Difference; the ledger gets a row only
//       // where Change != 0. Names, manufacturer number, vendor name, calculation factor, unit value and value basis are copied from the row.
//       // StockBefore = row.Stock, Counted = row.Counted, CountedValue = row.CountedValue. VendorId = row.VendorId.
//       public static IReadOnlyList<InventoryBookingLine> BookingLines(Guid runId, IReadOnlyList<EvaluationRow> rows);
//
//       // The preview numbers over ALL evaluated rows (not a page): ArticleCount = rows with Difference != 0;
//       // ValueChange = Σ Difference × UnitValue over those rows, rounded to two decimals, midpoint away from zero.
//       public static (int ArticleCount, decimal ValueChange) Preview(IReadOnlyList<EvaluationRow> rows);
//
//       // Lowest stock of one article after the Stichzeitpunkt T for a negative change d (d < 0):
//       //   stockAtCutoff + d + min(0, min prefix sum of laterDeltas)
//       // stockAtCutoff = S(T) (the row's Stock), laterDeltas = the Deltas of the article at the location with EffectiveAt >= T, in
//       // ascending EffectiveAt order (ties by id). An empty list gives stockAtCutoff + d. Only meaningful for d < 0.
//       public static decimal LowestStockAfter(decimal stockAtCutoff, decimal change, IReadOnlyList<decimal> laterDeltas);
//
//       // The "negativeStock" list of the preview (clarification Q3): rows with Difference < 0 whose LowestStockAfter is below 0.
//       // laterDeltasByArticle has an entry per article with later movements; a missing entry means none. Positive differences are never
//       // listed. Ordered like the evaluation: vendor name, article name (ignoring case), article id.
//       public static IReadOnlyList<NegativeStockLine> NegativeStock(
//           IReadOnlyList<EvaluationRow> rows,
//           IReadOnlyDictionary<Guid, IReadOnlyList<decimal>> laterDeltasByArticle);
//   }
//
//   public sealed record NegativeStockLine(Guid ArticleId, string ArticleName, decimal LowestStock);
//
// Rules the tests pin:
// - BookingLines returns one line per row in the input order; no row is dropped, also when Change is 0.
// - Preview counts only rows with a difference other than 0; a row with stock 0 and counted 0 never reaches it.
// - Preview rounds the sum once (not per row) and keeps the sign of the change.
// - LowestStockAfter ignores prefix sums of positive deltas unless they are followed by a decrease (only the minimum prefix counts).

using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Articles;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.MovementReasons;
using Kilian.Api.Stock;
using Kilian.Api.StockLocations;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Inventory;

/// <summary>An article whose booked decrease would take its stock below 0 after the Stichzeitpunkt (clarification Q3).</summary>
public sealed record NegativeStockLine(Guid ArticleId, string ArticleName, decimal LowestStock);

/// <summary>The pure functions of the booking of a closed run (feature 006, US6, research R8 and R9). See the header above.</summary>
public static class InventoryBooking
{
    /// <summary>One frozen line per evaluated row, also for rows without a difference (R9).</summary>
    public static IReadOnlyList<InventoryBookingLine> BookingLines(Guid runId, IReadOnlyList<EvaluationRow> rows) =>
        rows.Select(row => new InventoryBookingLine
        {
            RunId = runId,
            ArticleId = row.ArticleId,
            ArticleName = row.ArticleName,
            ManufacturerNumber = row.ManufacturerNumber,
            VendorName = row.VendorName,
            VendorId = row.VendorId,
            CalculationFactor = row.CalculationFactor,
            UnitValue = row.UnitValue,
            ValueBasis = row.ValueBasis,
            StockBefore = row.Stock,
            Counted = row.Counted,
            CountedValue = row.CountedValue,
            Change = row.Difference,
            Eans = string.Join(",", row.Eans),
            Valuations = row.Valuations.Select((v, position) => new InventoryBookingLineValuation
            {
                Position = position,
                RunId = runId,
                ArticleId = row.ArticleId,
                UnitValue = v.UnitValue,
                IsAdjusted = v.IsAdjusted,
                Counted = v.Counted,
                CountedValue = v.CountedValue,
            }).ToList(),
        }).ToList();

    /// <summary>The preview numbers over all evaluated rows: the rows with a difference, and their signed value change rounded once.</summary>
    public static (int ArticleCount, decimal ValueChange) Preview(IReadOnlyList<EvaluationRow> rows)
    {
        var differing = rows.Where(row => row.Difference != 0).ToList();
        var valueChange = differing.Sum(row => row.Difference * row.UnitValue);
        return (differing.Count, decimal.Round(valueChange, 2, MidpointRounding.AwayFromZero));
    }

    /// <summary>The lowest stock of one article after the Stichzeitpunkt for a negative change (see the header).</summary>
    public static decimal LowestStockAfter(decimal stockAtCutoff, decimal change, IReadOnlyList<decimal> laterDeltas)
    {
        var running = 0m;
        var lowestPrefix = 0m;
        foreach (var delta in laterDeltas)
        {
            running += delta;
            lowestPrefix = Math.Min(lowestPrefix, running);
        }

        return stockAtCutoff + change + lowestPrefix;
    }

    /// <summary>The articles whose booked decrease takes the stock below 0, ordered like the evaluation.</summary>
    public static IReadOnlyList<NegativeStockLine> NegativeStock(
        IReadOnlyList<EvaluationRow> rows,
        IReadOnlyDictionary<Guid, IReadOnlyList<decimal>> laterDeltasByArticle)
    {
        var none = Array.Empty<decimal>();
        return rows
            .Where(row => row.Difference < 0)
            .Select(row => (Row: row, Lowest: LowestStockAfter(
                row.Stock,
                row.Difference,
                laterDeltasByArticle.TryGetValue(row.ArticleId, out var deltas) ? deltas : none)))
            .Where(item => item.Lowest < 0)
            .OrderBy(item => item.Row.VendorName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Row.ArticleName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Row.ArticleId)
            .Select(item => new NegativeStockLine(item.Row.ArticleId, item.Row.ArticleName, item.Lowest))
            .ToList();
    }

    /// <summary>Row locks are taken in ranges of this many ids (a statement takes at most 2.100 parameters), each range in id order.</summary>
    private const int LockChunk = 1000;

    /// <summary>
    /// The evaluated rows of a closed run, its preview numbers and the negative-stock list, as <c>bookInventoryRun</c> and
    /// <c>getInventoryBookingPreview</c> compute them (research R8). A closed run is past its Stichzeitpunkt, so the stock is S(T).
    /// </summary>
    internal static async Task<(IReadOnlyList<EvaluationRow> Rows, BookingPreviewResponse Preview)> PreviewAsync(KilianDbContext db, InventoryRun run, CancellationToken cancellationToken)
    {
        var (articles, stock, counted) = await InventoryRunEndpoints.OpenEvaluationInputAsync(db, run, passed: true, cancellationToken);
        var rows = InventoryEvaluation.Rows(articles, stock, counted);
        var (articleCount, valueChange) = Preview(rows);
        var decreased = rows.Where(row => row.Difference < 0).Select(row => row.ArticleId).Distinct().ToList();
        var laterDeltas = await InventoryRunEndpoints.LaterDeltasAsync(db, run, decreased, cancellationToken);
        var negative = NegativeStock(rows, laterDeltas);
        var preview = new BookingPreviewResponse(
            articleCount,
            valueChange,
            negative.Select(line => new BookingPreviewNegativeStock(new BookingPreviewArticle(line.ArticleId, line.ArticleName), line.LowestStock)).ToList());
        return (rows, preview);
    }

    private sealed record BookingBody(int ExpectedArticleCount, decimal ExpectedValueChange);

    /// <summary>Reads <c>expectedArticleCount</c> and <c>expectedValueChange</c>; a missing, wrongly typed or invalid value is a field error.</summary>
    private static bool TryReadBody(JsonElement root, out BookingBody? body, out Dictionary<string, string[]> errors)
    {
        errors = [];
        var count = JsonBody.GetDecimal(root, "expectedArticleCount");
        if (count is null)
        {
            errors["expectedArticleCount"] = ["required"];
        }
        else if (count < 0 || count != decimal.Truncate(count.Value) || count > int.MaxValue)
        {
            errors["expectedArticleCount"] = ["invalidNumber"];
        }

        var value = JsonBody.GetDecimal(root, "expectedValueChange");
        if (value is null)
        {
            errors["expectedValueChange"] = ["required"];
        }

        body = errors.Count == 0 ? new BookingBody((int)count!.Value, value!.Value) : null;
        return errors.Count == 0;
    }

    /// <summary>
    /// <c>POST /api/inventory-runs/{id}/book</c> (research R8): books the differences of a closed run in one transaction. The run is locked
    /// first, then the evaluated articles in id order and the location (the order of the finalizer in <see cref="MovementFinalizer"/>, so the
    /// two cannot deadlock). When the numbers differ from the expectation, nothing is written (409 <c>bookingChanged</c> with the new preview).
    /// </summary>
    internal static async Task<IResult> BookAsync(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ShopClock shop,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        if (await InventoryRunEndpoints.CheckPreconditions(context, db, id, time, shop, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var request = context.Request;
        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        if (!TryReadBody(root, out var expected, out var errors))
        {
            return Results.ValidationProblem(errors);
        }

        var logger = loggers.CreateLogger("Kilian.Api.Inventory");
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var now = time.GetUtcNow();

        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            var run = await db.LockAsync<InventoryRun>(id, cancellationToken);
            if (run is null)
            {
                return new InventoryRunEndpoints.Outcome(Preconditions.NotFound());
            }

            if (Preconditions.Check(request, run.RowVersion) is { } stale)
            {
                return new InventoryRunEndpoints.Outcome(stale);
            }

            if (run.Status == InventoryStatus.Booked)
            {
                return InventoryRunEndpoints.Refuse("booked");
            }

            if (run.Status != InventoryStatus.Closed)
            {
                return InventoryRunEndpoints.Refuse("notClosed");
            }

            // Closing already requires it; checked again here against the clock of this request.
            if (now < run.CutoffAt)
            {
                return InventoryRunEndpoints.Refuse("tooEarly", new Dictionary<string, object?> { ["closableFrom"] = shop.ClosableFrom(run.InventoryDate) });
            }

            // Lock order: run, articles (id order), location. The articles are found first, then locked, then evaluated again with their
            // data and valuations stable until the commit.
            var (articles, stock, counted) = await InventoryRunEndpoints.OpenEvaluationInputAsync(db, run, passed: true, cancellationToken);
            var articleIds = stock.Select(s => s.ArticleId).Concat(counted.Select(c => c.ArticleId)).Distinct().Order().ToList();
            foreach (var chunk in articleIds.Chunk(LockChunk))
            {
                await db.LockIdsAsync<Article>(chunk, cancellationToken);
            }

            await db.LockIdsAsync<StockLocation>([run.LocationId], cancellationToken);

            var (rows, preview) = await PreviewAsync(db, run, cancellationToken);
            if (preview.ArticleCount != expected!.ExpectedArticleCount
                || preview.ValueChange != decimal.Round(expected.ExpectedValueChange, 2, MidpointRounding.AwayFromZero))
            {
                return InventoryRunEndpoints.Refuse("bookingChanged", new Dictionary<string, object?> { ["preview"] = preview });
            }

            var effectiveAt = run.CutoffAt - TimeSpan.FromTicks(1);
            var movement = new StockMovement
            {
                Type = MovementType.Correction,
                Status = MovementStatus.Finalized,
                ReasonId = MovementReason.InventoryId,
                InventoryRunId = run.Id,
                CreatedAt = now,
                CreatedById = actor.Id,
                CreatedByName = actor.DisplayName,
                LastChangedAt = now,
                LastChangedById = actor.Id,
                LastChangedByName = actor.DisplayName,
                FinalizedAt = now,
                FinalizedByName = actor.DisplayName,
                EffectiveAt = effectiveAt,
            };

            var differing = rows.Where(row => row.Difference != 0)
                .OrderBy(row => row.VendorName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.ArticleName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.ArticleId)
                .ToList();
            for (var i = 0; i < differing.Count; i++)
            {
                var row = differing[i];
                movement.Lines.Add(new StockMovementLine
                {
                    Id = Guid.CreateVersion7(),
                    MovementId = movement.Id,
                    Position = (short)i,
                    ArticleId = row.ArticleId,
                    ArticleName = row.ArticleName,
                    LocationId = run.LocationId,
                    Quantity = row.Difference,
                    EnteredAs = EnteredAs.NewCount,
                    BaseStock = row.Stock,
                });
                db.StockEntries.Add(new StockEntry
                {
                    MovementId = movement.Id,
                    ArticleId = row.ArticleId,
                    LocationId = run.LocationId,
                    Delta = row.Difference,
                    EffectiveAt = effectiveAt,
                });
            }

            db.StockMovements.Add(movement);
            var reason = new NamedRef(MovementReason.InventoryId, "Inventur");
            db.HistoryEntries.Add(StockMovementEndpoints.NewEntry(actor, now, movement.Id, HistoryEvent.Created, HistoryChange.Created([("reason", reason.ToJson())])));
            db.HistoryEntries.Add(StockMovementEndpoints.NewEntry(actor, now, movement.Id, HistoryEvent.Finalized, MovementLedger.FinalizedChanges(movement)));

            db.InventoryBookingLines.AddRange(BookingLines(run.Id, rows));

            var runRef = (await InventoryRunRef.LoadAsync(db, [run.Id], cancellationToken)).GetValueOrDefault(run.Id);
            var movementRef = MovementRef.Of(movement.Id, movement.Type, movement.Status, movement.CreatedAt, movement.EffectiveAt, runRef);
            run.Status = InventoryStatus.Booked;
            run.MovementId = movement.Id;
            run.BookedAt = now;
            run.BookedByName = actor.DisplayName;
            run.LastChangedAt = now;
            run.LastChangedById = actor.Id;
            run.LastChangedByName = actor.DisplayName;
            db.HistoryEntries.Add(InventoryRunEndpoints.NewEntry(actor, now, run.Id, HistoryEvent.Booked, InventoryHistory.Booked(movementRef, preview.ArticleCount, preview.ValueChange)));

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new InventoryRunEndpoints.Outcome(null, RunId: id);
        });

        return await InventoryRunEndpoints.FinishWrite(context, db, logger, id, outcome, HistoryEvent.Booked, time, shop, cancellationToken);
    }
}
