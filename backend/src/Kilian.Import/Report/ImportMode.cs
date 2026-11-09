namespace Kilian.Import.Report;

/// <summary>The mode of a run: a trial is rolled back, an import is committed.</summary>
public enum ImportMode
{
    /// <summary>Full run, then rollback.</summary>
    Trial,

    /// <summary>Full run, commit on success.</summary>
    Import,
}
