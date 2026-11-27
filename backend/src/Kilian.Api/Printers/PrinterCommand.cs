namespace Kilian.Api.Printers;

/// <summary>The commands KILIAN sends to a printer's connector (data-model.md). Stored as <c>tinyint</c>.</summary>
public enum PrinterCommandKind : byte
{
    /// <summary>Remove KILIAN's jobs from the printer's queue.</summary>
    ClearQueue = 0,
}

/// <summary>The state of a printer command (data-model.md). Stored as <c>tinyint</c>.</summary>
public enum PrinterCommandStatus : byte
{
    Pending = 0,
    Done = 1,
    Failed = 2,
    Expired = 3,
}

/// <summary>
/// A command for a printer's connector (table <c>PrinterCommands</c>). Operational data: rows older than 24 h are removed before each
/// insert. <see cref="PrinterId"/> has no foreign key, so a deleted printer's command simply never completes.
/// </summary>
public sealed class PrinterCommand
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid PrinterId { get; set; }

    public PrinterCommandKind Command { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Entra <c>oid</c> of the actor. Personal data, retained at most 24 h, never exposed.</summary>
    public string ActorId { get; set; } = "";

    public PrinterCommandStatus Status { get; set; } = PrinterCommandStatus.Pending;

    /// <summary>Set with <see cref="PrinterCommandStatus.Done"/>.</summary>
    public int? RemovedJobs { get; set; }

    /// <summary>Set with <see cref="PrinterCommandStatus.Done"/>.</summary>
    public int? RemovedLabels { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }
}
