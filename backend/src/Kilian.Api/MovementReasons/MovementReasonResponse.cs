using Kilian.Api.History;

namespace Kilian.Api.MovementReasons;

/// <summary>
/// The <c>MovementReason</c> schema of the API contract (the entity is <see cref="MovementReason"/>). <see cref="FixedKind"/> is
/// <c>purchase</c>, <c>sale</c>, <c>transfer</c>, <c>reversal</c> or <c>null</c> for reasons the Admin created.
/// </summary>
public sealed record MovementReasonResponse(Guid Id, string Name, bool IsActive, string? FixedKind, string CorrectionDirection, string Etag)
{
    public static MovementReasonResponse From(MovementReason reason) =>
        new(reason.Id, reason.Name, reason.IsActive, FixedKindName(reason.FixedKind), CorrectionDirections.Name(reason.CorrectionDirection), Hosting.ETags.Format(reason.RowVersion));

    public static string? FixedKindName(MovementReasonKind? kind) => kind switch
    {
        MovementReasonKind.Purchase => "purchase",
        MovementReasonKind.Sale => "sale",
        MovementReasonKind.Transfer => "transfer",
        MovementReasonKind.Reversal => "reversal",
        MovementReasonKind.Inventory => "inventory",
        _ => null,
    };
}

/// <summary>The <c>MovementReasonDetails</c> schema: a <see cref="MovementReasonResponse"/> plus created and last-changed stamps.</summary>
public sealed record MovementReasonDetails(
    Guid Id,
    string Name,
    bool IsActive,
    string? FixedKind,
    string CorrectionDirection,
    string Etag,
    ChangeStamp Created,
    ChangeStamp LastChanged)
{
    public static MovementReasonDetails From(MovementReasonResponse reason, ChangeStamp created, ChangeStamp lastChanged) =>
        new(reason.Id, reason.Name, reason.IsActive, reason.FixedKind, reason.CorrectionDirection, reason.Etag, created, lastChanged);
}
