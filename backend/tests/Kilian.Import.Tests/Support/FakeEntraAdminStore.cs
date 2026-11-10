using Kilian.Import.Azure;

namespace Kilian.Import.Tests.Support;

/// <summary>
/// An in-memory Entra administrator store for the guard tests. Failures are injected per operation; <see cref="OnWrite"/> runs before
/// every set or delete, so a test can check the state of the world at that moment (for example that the snapshot exists).
/// </summary>
public sealed class FakeEntraAdminStore : IEntraAdminStore
{
    /// <summary>The administrator currently on the server; null when there is none.</summary>
    public EntraAdmin? Current { get; set; }

    /// <summary>When set, <see cref="GetAsync"/> throws it.</summary>
    public Exception? GetFailure { get; set; }

    /// <summary>When set, <see cref="SetAsync"/> throws it.</summary>
    public Exception? SetFailure { get; set; }

    /// <summary>When set, <see cref="DeleteAsync"/> throws it.</summary>
    public Exception? DeleteFailure { get; set; }

    /// <summary>Called before every write (set, delete).</summary>
    public Action? OnWrite { get; set; }

    /// <summary>How many writes (set, delete) were made.</summary>
    public int Writes { get; private set; }

    /// <inheritdoc />
    public Task<EntraAdmin?> GetAsync(CancellationToken cancellationToken) =>
        GetFailure is not null ? throw GetFailure : Task.FromResult(Current);

    /// <inheritdoc />
    public Task SetAsync(EntraAdmin admin, CancellationToken cancellationToken)
    {
        OnWrite?.Invoke();
        Writes++;
        if (SetFailure is not null)
        {
            throw SetFailure;
        }

        Current = admin;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DeleteAsync(CancellationToken cancellationToken)
    {
        OnWrite?.Invoke();
        Writes++;
        if (DeleteFailure is not null)
        {
            throw DeleteFailure;
        }

        Current = null;
        return Task.CompletedTask;
    }
}
