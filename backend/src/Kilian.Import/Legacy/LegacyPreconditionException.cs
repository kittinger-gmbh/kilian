namespace Kilian.Import.Legacy;

/// <summary>
/// The restored backup cannot be imported as it is (FR-020): a table or column is missing, or a bookkeeping place has another label.
/// Nothing is written; the message is German. Mapped to exit code 2 by the run.
/// </summary>
public sealed class LegacyPreconditionException : Exception
{
    /// <summary>Creates the exception for missing tables or columns.</summary>
    /// <param name="missing">Each <c>table.column</c> entry that is missing (or the table alone when the table is absent).</param>
    public LegacyPreconditionException(IReadOnlyList<string> missing)
        : base(BuildMessage(missing))
    {
        Missing = missing;
    }

    /// <summary>Creates the exception with a German message for any other mismatch.</summary>
    /// <param name="message">What is wrong, in German.</param>
    public LegacyPreconditionException(string message)
        : base(message)
    {
        Missing = [];
    }

    /// <summary>The missing entries, each <c>table.column</c> (or the table alone when the table is absent); empty for other mismatches.</summary>
    public IReadOnlyList<string> Missing { get; }

    private static string BuildMessage(IReadOnlyList<string> missing) =>
        "Die alte Datenbank enthält nicht alle benötigten Tabellen und Spalten: " + string.Join(", ", missing) + ".";
}
