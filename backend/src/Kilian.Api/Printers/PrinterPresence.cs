using Kilian.Api.Labels;
using Microsoft.Extensions.Caching.Memory;

namespace Kilian.Api.Printers;

/// <summary>
/// Whether a printer's installation is connected to the relay (research R5): asked per printer and cached for 5 seconds, so a poll of
/// the printer lists does not call Web PubSub per row. <see cref="Invalidate"/> drops the entry after an action that changes the connection.
/// </summary>
public sealed class PrinterPresence(ILabelRelay relay, IMemoryCache cache)
{
    /// <summary>How long a presence answer is reused.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(5);

    /// <summary>Whether the printer is connected, from the cache when it is fresh.</summary>
    public async Task<bool> IsConnectedAsync(Guid printerId, CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(Key(printerId), out bool cached))
        {
            return cached;
        }

        var connected = await relay.IsConnectedAsync(printerId, cancellationToken);
        cache.Set(Key(printerId), connected, Lifetime);
        return connected;
    }

    /// <summary>Drops the cached answer of one printer.</summary>
    public void Invalidate(Guid printerId) => cache.Remove(Key(printerId));

    private static string Key(Guid printerId) => $"printer-presence:{printerId:D}";
}
