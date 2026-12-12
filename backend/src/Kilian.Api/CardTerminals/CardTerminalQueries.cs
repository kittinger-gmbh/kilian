using Kilian.Api.Data;
using Kilian.Api.History;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.CardTerminals;

/// <summary>The read models of the card terminals: the assigned registers, one terminal's details and the duplicate name check.</summary>
internal static class CardTerminalQueries
{
    /// <summary>The names of the registers per terminal (for the <c>registers</c> of the terminal responses).</summary>
    internal static async Task<Dictionary<Guid, List<AssignedRegisterResponse>>> AssignedRegistersAsync(KilianDbContext db, CancellationToken cancellationToken)
    {
        var rows = await db.Registers.AsNoTracking().Where(r => r.CardTerminalId != null)
            .OrderBy(r => r.Name).Select(r => new { TerminalId = r.CardTerminalId!.Value, r.Id, r.Name })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.TerminalId).ToDictionary(g => g.Key, g => g.Select(r => new AssignedRegisterResponse(r.Id, r.Name)).ToList());
    }

    /// <summary>One terminal's details with its status, registers and stamps; null when the terminal does not exist.</summary>
    internal static async Task<CardTerminalDetailsResponse?> DetailsAsync(Guid id, KilianDbContext db, CardTerminalStatusService statuses, CancellationToken cancellationToken)
    {
        var terminal = await db.CardTerminals.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (terminal is null)
        {
            return null;
        }

        var status = await statuses.StatusAsync(terminal, cancellationToken);
        var assigned = (await AssignedRegistersAsync(db, cancellationToken)).GetValueOrDefault(id) ?? [];
        var (created, lastChanged) = await HistoryEndpoints.ReadStamps(db, HistoryEntityType.CardTerminal, id, showActor: true, cancellationToken);
        return CardTerminalResponses.Details(terminal, status, assigned, created, lastChanged);
    }

    /// <summary>Another terminal has this name, ignoring case and surrounding spaces (the name is trimmed and the column collation ignores case).</summary>
    internal static Task<bool> NameTakenAsync(KilianDbContext db, Guid? exceptId, string name, CancellationToken cancellationToken)
    {
        var query = db.CardTerminals.Where(t => t.Name == name);
        if (exceptId is { } except)
        {
            query = query.Where(t => t.Id != except);
        }

        return query.AnyAsync(cancellationToken);
    }
}
