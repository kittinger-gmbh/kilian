using Kilian.Api.Data;

namespace Kilian.Import.Target;

/// <summary>Counts the tracked entities and saves and clears the context every <see cref="MasterDataWriter.ChunkSize"/> of them (research R9).</summary>
internal sealed class Chunk(KilianDbContext context, CancellationToken cancellationToken)
{
    private int _pending;

    /// <summary>Notes that entities were added to the context and flushes when the chunk is full.</summary>
    /// <param name="entities">The number of tracked entities added.</param>
    /// <returns>True when the chunk was full and has been saved (a point to report progress).</returns>
    public async Task<bool> AddedAsync(int entities)
    {
        _pending += entities;
        if (_pending < MasterDataWriter.ChunkSize)
        {
            return false;
        }

        await FlushAsync();
        return true;
    }

    /// <summary>Saves what is pending and clears the change tracker.</summary>
    public async Task FlushAsync()
    {
        if (_pending == 0)
        {
            return;
        }

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        _pending = 0;
    }
}
