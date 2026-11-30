namespace Kilian.Import.Checks;

/// <summary>Collects the findings of one run in the order they were found.</summary>
public sealed class Findings
{
    private readonly List<Finding> _items = [];

    /// <summary>All findings, in the order they were added.</summary>
    public IReadOnlyList<Finding> All => _items;

    /// <summary>True when at least one blocking finding exists; nothing may be written then.</summary>
    public bool HasBlocking => _items.Any(finding => finding.Severity == FindingSeverity.Blocking);

    /// <summary>Adds a finding.</summary>
    /// <param name="finding">The finding.</param>
    public void Add(Finding finding) => _items.Add(finding);

    /// <summary>The findings of one severity, in the order they were added.</summary>
    /// <param name="severity">The severity to select.</param>
    public IReadOnlyList<Finding> Of(FindingSeverity severity) =>
        _items.Where(finding => finding.Severity == severity).ToList();
}
