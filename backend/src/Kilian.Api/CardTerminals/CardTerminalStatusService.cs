using Kilian.Api.Data;
using Kilian.Api.Pos;
using Kilian.Api.SumUp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Kilian.Api.CardTerminals;

/// <summary>The effective status names of a card terminal (contract <c>CardTerminalStatus</c>, research R8).</summary>
public static class CardTerminalStatuses
{
    public const string Online = "online";
    public const string Offline = "offline";
    public const string Busy = "busy";
    public const string BusyUnclear = "busyUnclear";
    public const string LockInactive = "lockInactive";
    public const string Inactive = "inactive";
}

/// <summary>The effective status of one terminal, with what SumUp reported about its device (<see cref="Reader"/> is <c>null</c> when SumUp did not answer).</summary>
/// <param name="Status">One of <see cref="CardTerminalStatuses"/>.</param>
/// <param name="Reader">The reader status SumUp reported, or <c>null</c> for inactive terminals and failed calls.</param>
/// <param name="UnpairedAtSumUp">True when SumUp answered 404 for the reader.</param>
public sealed record CardTerminalStatusInfo(string Status, ReaderStatus? Reader, bool UnpairedAtSumUp);

/// <summary>
/// The effective status of card terminals (research R8): <c>inactive</c>, <c>lockInactive</c> (only for a proven-supported terminal whose lock is off, R17), <c>busyUnclear</c> (an <c>unclear</c>
/// card payment on the terminal, of any register; checked before <c>busy</c>), <c>busy</c> (an active card payment, or SumUp's state is
/// not idle), <c>offline</c> (SumUp reports OFFLINE, or SumUp is unreachable or no longer knows the reader), else <c>online</c>.
/// SumUp's reader status is cached for 10 seconds per terminal in memory. Holds no transaction: it only reads.
/// </summary>
public sealed class CardTerminalStatusService(KilianDbContext db, ISumUpClient sumUp, IMemoryCache cache)
{
    /// <summary>How long a SumUp reader status is reused.</summary>
    public static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(10);

    private const string Offline = "OFFLINE";
    private const string Idle = "IDLE";
    private const string UpdatingFirmware = "UPDATING_FIRMWARE";

    private static readonly CardPaymentStatus[] ActiveStatuses =
        [CardPaymentStatus.Starting, CardPaymentStatus.Running, CardPaymentStatus.TimingOut, CardPaymentStatus.Unclear];

    /// <summary>The status of every terminal in <paramref name="terminals"/>, keyed by terminal id.</summary>
    public async Task<IReadOnlyDictionary<Guid, CardTerminalStatusInfo>> StatusesAsync(IEnumerable<CardTerminal> terminals, CancellationToken cancellationToken)
    {
        var list = terminals.ToList();
        var payments = list.Count == 0
            ? []
            : await db.CardPayments.AsNoTracking()
                .Where(p => p.TerminalId != null && ActiveStatuses.Contains(p.Status))
                .Select(p => new PaymentState(p.TerminalId!.Value, p.Status))
                .ToListAsync(cancellationToken);

        var result = new Dictionary<Guid, CardTerminalStatusInfo>(list.Count);
        foreach (var terminal in list)
        {
            if (!terminal.IsActive)
            {
                result[terminal.Id] = new CardTerminalStatusInfo(CardTerminalStatuses.Inactive, null, false);
                continue;
            }

            var reader = await ReaderAsync(terminal, cancellationToken);
            result[terminal.Id] = new CardTerminalStatusInfo(
                Effective(terminal, payments.Where(p => p.TerminalId == terminal.Id).Select(p => p.Status).ToList(), reader.Reader),
                reader.Reader,
                reader.Unpaired);
        }

        return result;
    }

    /// <summary>The status of one terminal (see <see cref="StatusesAsync"/>).</summary>
    public async Task<CardTerminalStatusInfo> StatusAsync(CardTerminal terminal, CancellationToken cancellationToken) =>
        (await StatusesAsync([terminal], cancellationToken))[terminal.Id];

    /// <summary>Drops the cached SumUp status of a terminal, after a change that alters what SumUp reports (pairing, lock, rename, removal).</summary>
    public void Forget(Guid terminalId) => cache.Remove(CacheKey(terminalId));

    /// <summary>
    /// True only for a terminal whose support was proven and whose lock is not active (research R17). An unsupported or unproven terminal
    /// takes card payments.
    /// </summary>
    public static bool BlocksPayments(CardTerminal terminal) =>
        terminal.MenuLockSupport == MenuLockSupports.Supported && !terminal.MenuLockActive;

    /// <summary>Priority of the effective status (R8).</summary>
    internal static string Effective(CardTerminal terminal, IReadOnlyCollection<CardPaymentStatus> activePayments, ReaderStatus? reader)
    {
        if (!terminal.IsActive)
        {
            return CardTerminalStatuses.Inactive;
        }

        if (BlocksPayments(terminal))
        {
            return CardTerminalStatuses.LockInactive;
        }

        if (activePayments.Contains(CardPaymentStatus.Unclear))
        {
            return CardTerminalStatuses.BusyUnclear;
        }

        if (activePayments.Count > 0)
        {
            return CardTerminalStatuses.Busy;
        }

        if (reader is null || string.Equals(reader.Status, Offline, StringComparison.OrdinalIgnoreCase))
        {
            return CardTerminalStatuses.Offline;
        }

        return reader.State is null or Idle or UpdatingFirmware ? CardTerminalStatuses.Online : CardTerminalStatuses.Busy;
    }

    private async Task<(ReaderStatus? Reader, bool Unpaired)> ReaderAsync(CardTerminal terminal, CancellationToken cancellationToken)
    {
        var key = CacheKey(terminal.Id);
        if (cache.TryGetValue(key, out CachedReader? cached) && cached is not null)
        {
            return (cached.Reader, cached.Unpaired);
        }

        var result = await sumUp.GetStatusAsync(terminal.ReaderId, cancellationToken);
        var entry = result.IsSuccess
            ? new CachedReader(result.Value, false)
            : new CachedReader(null, result.Failure!.Unpaired);
        cache.Set(key, entry, CacheDuration);
        return (entry.Reader, entry.Unpaired);
    }

    private static string CacheKey(Guid terminalId) => $"cardTerminal:reader:{terminalId:N}";

    private sealed record CachedReader(ReaderStatus? Reader, bool Unpaired);

    private sealed record PaymentState(Guid TerminalId, CardPaymentStatus Status);
}
