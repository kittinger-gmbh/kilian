using Kilian.Api.History;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging;

namespace Kilian.Api.Stock;

/// <summary>
/// The structured log lines of stock movements (plan, principle III): one line per action with the movement's id, number, event, type
/// and line count, and one line per refusal with its code. Never names, EANs or quantities of articles.
/// </summary>
internal static class StockLog
{
    /// <summary>The action of a stored movement: <c>StockMovement {Id} {Number} {Event} {Type} {LineCount}</c>.</summary>
    public static void Action(ILogger logger, Guid id, int number, MovementType type, int lineCount, HistoryEvent historyEvent) =>
        logger.LogInformation("StockMovement {Id} {Number} {Event} {Type} {LineCount}", id, number, historyEvent, type, lineCount);

    /// <summary>A refusal with its code; <paramref name="id"/> is <c>null</c> when the movement is not stored yet (a create).</summary>
    public static void Refused(ILogger logger, Guid? id, HistoryEvent historyEvent, string code)
    {
        if (id is { } movementId)
        {
            logger.LogInformation("StockMovement {Id} {Event} refused, {Code}", movementId, historyEvent, code);
        }
        else
        {
            logger.LogInformation("StockMovement {Event} refused, {Code}", historyEvent, code);
        }
    }

    /// <summary>A 409 refusal of the movement: logged with its code; other results (404, 412) are not refusals of the document.</summary>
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
