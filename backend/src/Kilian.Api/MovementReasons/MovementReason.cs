namespace Kilian.Api.MovementReasons;

/// <summary>A reason for a stock correction (Bewegungsgrund). Table <c>MovementReasons</c>.</summary>
public sealed class MovementReason
{
    public const int NameMaxLength = 100;

    /// <summary>Fixed Guids of the five seeded reasons (data-model.md); the migration inserts them.</summary>
    public static readonly Guid PurchaseId = Guid.Parse("00000000-0000-7000-8000-000000000001");
    public static readonly Guid SaleId = Guid.Parse("00000000-0000-7000-8000-000000000002");
    public static readonly Guid TransferId = Guid.Parse("00000000-0000-7000-8000-000000000003");
    public static readonly Guid ReversalId = Guid.Parse("00000000-0000-7000-8000-000000000004");
    /// <summary>The reason of an inventory booking ("Inventur"); not selectable for manual corrections.</summary>
    public static readonly Guid InventoryId = Guid.Parse("00000000-0000-7000-8000-000000000005");

    /// <summary>Assigned by the server with <see cref="Guid.CreateVersion7()"/>; never changes, never reused.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Name { get; set; } = "";

    public bool IsActive { get; set; } = true;

    /// <summary>Set only on the four seeded reasons; they cannot be changed, deactivated or deleted (<c>fixedReason</c>).</summary>
    public MovementReasonKind? FixedKind { get; set; }

    /// <summary>
    /// Which direction a manual correction with this reason may change the stock (broken articles can only decrease). Always
    /// <see cref="CorrectionDirection.Both"/> on the fixed reasons, which corrections do not use.
    /// </summary>
    public CorrectionDirection CorrectionDirection { get; set; } = CorrectionDirection.Both;

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag.</summary>
    public byte[] RowVersion { get; set; } = [];
}

/// <summary>The seeded reasons. Stored as <c>tinyint</c>; append only, never renumber.</summary>
public enum MovementReasonKind : byte
{
    Purchase = 1,
    Sale = 2,
    Transfer = 3,
    Reversal = 4,
    Inventory = 5,
}

/// <summary>The stock changes a correction with a reason may book. Stored as <c>tinyint</c>; append only, never renumber.</summary>
public enum CorrectionDirection : byte
{
    Both = 0,
    Increase = 1,
    Decrease = 2,
}

public static class CorrectionDirections
{
    public static string Name(CorrectionDirection direction) => direction switch
    {
        CorrectionDirection.Increase => "increase",
        CorrectionDirection.Decrease => "decrease",
        _ => "both",
    };

    public static CorrectionDirection? Parse(string? value) => value switch
    {
        "both" => CorrectionDirection.Both,
        "increase" => CorrectionDirection.Increase,
        "decrease" => CorrectionDirection.Decrease,
        _ => null,
    };

    /// <summary>Whether a signed change (never 0 here) is allowed.</summary>
    public static bool Allows(CorrectionDirection direction, decimal change) => direction switch
    {
        CorrectionDirection.Increase => change > 0m,
        CorrectionDirection.Decrease => change < 0m,
        _ => true,
    };
}
