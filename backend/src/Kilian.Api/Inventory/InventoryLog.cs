using Kilian.Api.History;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging;

namespace Kilian.Api.Inventory;

/// <summary>
/// The structured log lines of inventory runs (plan, principle III, pattern <see cref="Stock.StockLog"/>): one line per action with the run's
/// id, event and counts, one line per refusal with its code, and one line per scan with the outcome only. Never names, EANs or quantities.
/// </summary>
internal static class InventoryLog
{
    /// <summary>The action on a run: <c>InventoryRun {Id} {Event} {EntryCount} {ArticleCount}</c>.</summary>
    public static void Action(ILogger logger, Guid id, HistoryEvent historyEvent, int entryCount, int articleCount) =>
        logger.LogInformation("InventoryRun {Id} {Event} {EntryCount} {ArticleCount}", id, historyEvent, entryCount, articleCount);

    /// <summary>A scan in a run with its outcome (for example <c>found</c> or <c>unknownEan</c>): <c>InventoryRun {Id} Scanned {Outcome}</c>.</summary>
    public static void Scanned(ILogger logger, Guid id, string outcome) =>
        logger.LogInformation("InventoryRun {Id} Scanned {Outcome}", id, outcome);

    /// <summary>A manual entry in a run with its outcome (for example <c>saved</c> or <c>articleChanged</c>): <c>InventoryRun {Id} Entered {Outcome}</c>.</summary>
    public static void Entered(ILogger logger, Guid id, string outcome) =>
        logger.LogInformation("InventoryRun {Id} Entered {Outcome}", id, outcome);

    /// <summary>A change of an entry with its outcome (for example <c>saved</c> or <c>entryChanged</c>): <c>InventoryRun {Id} EntryChanged {Outcome}</c>.</summary>
    public static void EntryChanged(ILogger logger, Guid id, string outcome) =>
        logger.LogInformation("InventoryRun {Id} EntryChanged {Outcome}", id, outcome);

    /// <summary>A deletion of an entry with its outcome: <c>InventoryRun {Id} EntryDeleted {Outcome}</c>.</summary>
    public static void EntryDeleted(ILogger logger, Guid id, string outcome) =>
        logger.LogInformation("InventoryRun {Id} EntryDeleted {Outcome}", id, outcome);

    /// <summary>A refusal with its code; <paramref name="id"/> is <c>null</c> when the run is not stored yet (a create).</summary>
    public static void Refused(ILogger logger, Guid? id, HistoryEvent historyEvent, string code)
    {
        if (id is { } runId)
        {
            logger.LogInformation("InventoryRun {Id} {Event} refused, {Code}", runId, historyEvent, code);
        }
        else
        {
            logger.LogInformation("InventoryRun {Event} refused, {Code}", historyEvent, code);
        }
    }

    /// <summary>A 409 refusal of the run: logged with its code; other results (404, 412) are not refusals of the document.</summary>
    public static void Refused(ILogger logger, Guid id, HistoryEvent historyEvent, IResult refusal)
    {
        if (refusal is ProblemHttpResult { ProblemDetails.Extensions: var extensions }
            && extensions.TryGetValue("code", out var code)
            && code is not null)
        {
            Refused(logger, id, historyEvent, code.ToString()!);
        }
    }
}
