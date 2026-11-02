namespace Kilian.Api.Articles;

/// <summary>A stored EAN that stays after a save, with its insertion order (<c>ArticleEans.AddedOrder</c>).</summary>
public sealed record StoredEan(string Ean, long AddedOrder);

/// <summary>The main EAN after a save, or the error code <c>notInList</c> when the requested main EAN is not in the new list.</summary>
public sealed record MainEanResult(string? MainEan, string? Error);

/// <summary>The main EAN rule (data-model.md, research R3). Pure function, no database access.</summary>
public static class MainEan
{
    public const string NotInList = "notInList";

    /// <summary>
    /// The main EAN after a save is the first that applies: the requested one when it is in the new list, the current main EAN when it is kept,
    /// the kept EAN with the lowest <c>AddedOrder</c>, the first added EAN in request order (the generated custom EAN last), or none for an empty list.
    /// A requested EAN that is not in the new list gives the error <c>notInList</c> and no main EAN.
    /// </summary>
    /// <param name="current">The stored main EAN before the save, or <c>null</c>.</param>
    /// <param name="kept">The stored EANs that stay, with their insertion order.</param>
    /// <param name="added">The new EANs in request order, the generated custom EAN last.</param>
    /// <param name="requested">The request's <c>mainEan</c>, or <c>null</c>.</param>
    public static MainEanResult Resolve(string? current, IReadOnlyList<StoredEan> kept, IReadOnlyList<string> added, string? requested)
    {
        if (requested is not null)
        {
            var inList = kept.Any(e => e.Ean == requested) || added.Contains(requested);
            return inList ? new MainEanResult(requested, null) : new MainEanResult(null, NotInList);
        }

        if (current is not null && kept.Any(e => e.Ean == current))
        {
            return new MainEanResult(current, null);
        }

        if (kept.Count > 0)
        {
            var earliest = kept.MinBy(e => e.AddedOrder)!;
            return new MainEanResult(earliest.Ean, null);
        }

        return new MainEanResult(added.Count > 0 ? added[0] : null, null);
    }
}
