namespace Kilian.Import.Checks;

/// <summary>How a finding affects the run (data-model "Checks").</summary>
public enum FindingSeverity
{
    /// <summary>The run stops before writing.</summary>
    Blocking,

    /// <summary>Reported; the run continues.</summary>
    Warning,

    /// <summary>An operator question that was answered (or asked during the run).</summary>
    Answer,

    /// <summary>
    /// A blocking finding about one article that was left out of the run by <c>--skip-blocked-articles</c>; the article is not
    /// imported and the run continues.
    /// </summary>
    Skipped,
}

/// <summary>
/// One result of the checks, rendered into the report as <c>[Code] Nr. … "Name" (Value): Message</c>.
/// </summary>
/// <param name="Severity">Blocking, warning or answer.</param>
/// <param name="Code">The check code, for example <c>articleNoVendor</c>. Searchable in the report.</param>
/// <param name="OldIds">The ids in the old system the finding is about.</param>
/// <param name="Name">The name in the old system, if the finding has one.</param>
/// <param name="Value">A value to show, already formatted, for example an EAN or a factor.</param>
/// <param name="Message">The German explanation.</param>
/// <param name="ArticleLevel">True when <paramref name="OldIds"/> are old article ids and the finding concerns only those articles.</param>
public sealed record Finding(
    FindingSeverity Severity,
    string Code,
    IReadOnlyList<int> OldIds,
    string? Name,
    string? Value,
    string Message,
    bool ArticleLevel = false);
