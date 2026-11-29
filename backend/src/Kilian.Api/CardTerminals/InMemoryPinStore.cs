using System.Collections.Concurrent;
using System.Globalization;

namespace Kilian.Api.CardTerminals;

/// <summary>A process-local <see cref="IPinStore"/> for tests and local runs (<c>CardTerminals:PinStore = InMemory</c> or test auth). Never for production.</summary>
public sealed class InMemoryPinStore : IPinStore
{
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, Entry>> _terminals = new();
    private long _counter;

    /// <summary>Whether <paramref name="version"/> of the terminal is marked active (for tests).</summary>
    public bool IsActive(Guid terminalId, string version) =>
        _terminals.TryGetValue(terminalId, out var versions) && versions.TryGetValue(version, out var entry) && entry.Active;

    /// <inheritdoc />
    public Task<string> WritePendingAsync(Guid terminalId, string pin, CancellationToken cancellationToken = default)
    {
        var version = Interlocked.Increment(ref _counter).ToString("D32", CultureInfo.InvariantCulture);
        _terminals.GetOrAdd(terminalId, _ => new())[version] = new Entry(pin, false);
        return Task.FromResult(version);
    }

    /// <inheritdoc />
    public Task ActivateAsync(Guid terminalId, string version, CancellationToken cancellationToken = default)
    {
        if (_terminals.TryGetValue(terminalId, out var versions) && versions.TryGetValue(version, out var entry))
        {
            versions[version] = entry with { Active = true };
            return Task.CompletedTask;
        }

        throw new InvalidOperationException("The PIN version does not exist.");
    }

    /// <inheritdoc />
    public Task<string?> ReadAsync(Guid terminalId, string version, CancellationToken cancellationToken = default) =>
        Task.FromResult(_terminals.TryGetValue(terminalId, out var versions) && versions.TryGetValue(version, out var entry) ? entry.Pin : null);

    /// <inheritdoc />
    public Task DeleteAsync(Guid terminalId, CancellationToken cancellationToken = default)
    {
        _terminals.TryRemove(terminalId, out _);
        return Task.CompletedTask;
    }

    private sealed record Entry(string Pin, bool Active);
}
