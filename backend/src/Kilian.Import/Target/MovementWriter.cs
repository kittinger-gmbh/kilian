using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.MovementReasons;
using Kilian.Api.Stock;
using Kilian.Api.StockLocations;
using Kilian.Import.Mapping;
using Kilian.Import.Report;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Import.Target;

/// <summary>
/// Writes the stock locations, the legacy correction reason and the planned movements into the target inside the open transaction
/// (research R8, R9). Every movement is written finalized, with all stamps at its old time and the import actor, and with the ledger rows
/// and the <c>Created</c> and <c>Finalized</c> history entries the app would have produced. The old user and comment are never stored.
/// </summary>
public static class MovementWriter
{
    /// <summary>The name of the reason the import creates for corrections that are not sales.</summary>
    public const string LegacyReasonName = "Korrektur (Altsystem)";

    /// <summary>Writes the locations, the reason (only when a movement needs it) and the movements.</summary>
    /// <param name="plan">The master data plan (locations, vendors, articles).</param>
    /// <param name="movements">The planned movements in replay order.</param>
    /// <param name="context">The context whose transaction is open; the caller commits or rolls back.</param>
    /// <param name="importedAt">The time of the import action, used for the history of the locations and the reason.</param>
    /// <param name="cancellationToken">Cancels the writes.</param>
    /// <param name="progress">Receives a line each time a chunk of movements has been saved; null for none.</param>
    public static async Task WriteAsync(
        MasterDataPlan plan,
        IReadOnlyList<PlannedMovement> movements,
        KilianDbContext context,
        DateTimeOffset importedAt,
        CancellationToken cancellationToken,
        Action<string>? progress = null)
    {
        var chunk = new Chunk(context, cancellationToken);
        var autoDetect = context.ChangeTracker.AutoDetectChangesEnabled;
        context.ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            foreach (var planned in plan.Locations)
            {
                var location = new StockLocation { Id = planned.Id, Name = planned.Name, IsActive = planned.IsActive };
                context.StockLocations.Add(location);
                context.HistoryEntries.Add(ImportActor.NewEntry(
                    HistoryEntityType.StockLocation, location.Id, HistoryEvent.Created, StockLocationHistory.Created(location), importedAt));
                await chunk.AddedAsync(2);
            }

            Guid? legacyReasonId = null;
            if (movements.Any(movement => movement.Reason == MovementReasonKey.LegacyCorrection))
            {
                var reason = new MovementReason
                {
                    Id = Guid.CreateVersion7(),
                    Name = LegacyReasonName,
                    IsActive = false,
                    FixedKind = null,
                    CorrectionDirection = CorrectionDirection.Both,
                };
                legacyReasonId = reason.Id;
                context.MovementReasons.Add(reason);
                context.HistoryEntries.Add(ImportActor.NewEntry(
                    HistoryEntityType.MovementReason, reason.Id, HistoryEvent.Created, MovementReasonHistory.Created(reason), importedAt));
                await chunk.AddedAsync(2);
            }

            // Locations and reason are saved before the movements refer to them.
            await chunk.FlushAsync();
            var names = await BuildNamesAsync(plan, legacyReasonId, context, cancellationToken);

            progress?.Invoke($"Lagerorte geschrieben; schreibe {ReportFormat.Count(movements.Count)} Lagerbewegungen");
            var movementsDone = 0;
            foreach (var planned in movements)
            {
                var reasonId = planned.Reason switch
                {
                    MovementReasonKey.Purchase => MovementReason.PurchaseId,
                    MovementReasonKey.Transfer => MovementReason.TransferId,
                    MovementReasonKey.Sale => MovementReason.SaleId,
                    _ => legacyReasonId!.Value,
                };
                movementsDone++;
                if (await chunk.AddedAsync(Add(context, planned, reasonId, names)))
                {
                    progress?.Invoke(MasterDataWriter.ProgressLine("Lagerbewegungen", movementsDone, movements.Count));
                }
            }

            await chunk.FlushAsync();
        }
        finally
        {
            context.ChangeTracker.AutoDetectChangesEnabled = autoDetect;
        }
    }

    /// <summary>The names of vendors, locations, reasons and articles, built once for all history entries.</summary>
    private static async Task<MovementNames> BuildNamesAsync(
        MasterDataPlan plan,
        Guid? legacyReasonId,
        KilianDbContext context,
        CancellationToken cancellationToken)
    {
        var names = new MovementNames();
        foreach (var vendor in plan.Vendors)
        {
            names.Vendors[vendor.Id] = vendor.Name;
        }

        foreach (var location in plan.Locations)
        {
            names.Locations[location.Id] = location.Name;
        }

        foreach (var article in plan.Articles)
        {
            names.Articles[article.Id] = article.Name;
        }

        var fixedIds = new[] { MovementReason.PurchaseId, MovementReason.SaleId, MovementReason.TransferId };
        foreach (var reason in await context.MovementReasons.AsNoTracking().Where(reason => fixedIds.Contains(reason.Id))
                     .Select(reason => new { reason.Id, reason.Name }).ToListAsync(cancellationToken))
        {
            names.Reasons[reason.Id] = reason.Name;
        }

        if (legacyReasonId is { } id)
        {
            names.Reasons[id] = LegacyReasonName;
        }

        return names;
    }

    /// <summary>Adds one movement with its children, ledger rows and history; returns the number of entities added.</summary>
    private static int Add(KilianDbContext context, PlannedMovement planned, Guid reasonId, MovementNames names)
    {
        var movement = new StockMovement
        {
            Id = planned.Id,
            Type = planned.Type,
            Status = MovementStatus.Finalized,
            ReasonId = reasonId,
            VendorId = planned.VendorId,
            SourceLocationId = planned.SourceLocationId,
            DestinationLocationId = planned.DestinationLocationId,
            CreatedAt = planned.OccurredAt,
            CreatedById = ImportActor.Id,
            CreatedByName = ImportActor.Name,
            LastChangedAt = planned.OccurredAt,
            LastChangedById = ImportActor.Id,
            LastChangedByName = ImportActor.Name,
            FinalizedAt = planned.OccurredAt,
            EffectiveAt = planned.OccurredAt,
            FinalizedByName = ImportActor.Name,
        };

        for (var index = 0; index < planned.Locations.Count; index++)
        {
            movement.Locations.Add(new StockMovementLocation { MovementId = movement.Id, LocationId = planned.Locations[index], Position = (byte)index });
        }

        var documentLines = new List<DocumentLine>(planned.Lines.Count);
        var counts = 0;
        for (var index = 0; index < planned.Lines.Count; index++)
        {
            var planLine = planned.Lines[index];
            var line = new StockMovementLine
            {
                Id = Guid.CreateVersion7(),
                MovementId = movement.Id,
                Position = (short)index,
                ArticleId = planLine.ArticleId,
                ArticleName = planLine.ArticleName,
                LocationId = planLine.LocationId,
                Quantity = planLine.Quantity,
                EnteredAs = planned.Type == MovementType.Correction ? EnteredAs.Change : null,
                BaseStock = planLine.BaseStock,
            };
            foreach (var count in planLine.Counts)
            {
                line.Counts.Add(new StockMovementLineCount { LineId = line.Id, LocationId = count.LocationId, Quantity = count.Quantity });
                counts++;
            }

            movement.Lines.Add(line);
            documentLines.Add(new DocumentLine(
                line.Id,
                planLine.ArticleId,
                line.LocationId,
                line.Quantity,
                line.EnteredAs,
                line.BaseStock,
                planLine.Counts.Select(count => new DocumentCount(count.LocationId, count.Quantity)).ToList()));
        }

        var ledger = planned.Type switch
        {
            MovementType.Delivery => MovementLedger.ForDelivery(movement),
            MovementType.Transfer => MovementLedger.ForTransfer(movement),
            _ => MovementLedger.ForCorrection(movement),
        };

        // The ledger rows take effect at the old time, like the movement; left unset, the column default would stamp the import time.
        foreach (var entry in ledger)
        {
            entry.EffectiveAt = planned.OccurredAt;
        }

        context.StockMovements.Add(movement);
        context.StockEntries.AddRange(ledger);
        context.HistoryEntries.Add(ImportActor.NewEntry(
            HistoryEntityType.StockMovement,
            movement.Id,
            HistoryEvent.Created,
            MovementHistory.Created(planned.Type, MovementHistory.HeaderOf(movement, names), documentLines, names),
            planned.OccurredAt));
        context.HistoryEntries.Add(ImportActor.NewEntry(
            HistoryEntityType.StockMovement,
            movement.Id,
            HistoryEvent.Finalized,
            MovementLedger.FinalizedChanges(movement),
            planned.OccurredAt));

        return 1 + movement.Locations.Count + movement.Lines.Count + counts + ledger.Count + 2;
    }
}
