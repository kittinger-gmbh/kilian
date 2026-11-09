namespace Kilian.Api.Hosting;

/// <summary>The direction of a list sort (query parameter <c>dir</c>).</summary>
public enum SortDirection
{
    Asc,
    Desc,
}

/// <summary>Reads the <c>dir</c> query parameter of the sortable lists (specs/008-list-sorting research R1).</summary>
public static class SortDirections
{
    /// <summary>Absent or blank is ascending; <c>asc</c> and <c>desc</c> ignore case; anything else is invalid.</summary>
    public static bool TryParse(string? value, out SortDirection direction)
    {
        direction = SortDirection.Asc;
        switch (value?.Trim().ToLowerInvariant())
        {
            case null or "" or "asc":
                return true;
            case "desc":
                direction = SortDirection.Desc;
                return true;
            default:
                return false;
        }
    }
}
