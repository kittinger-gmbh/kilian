using Kilian.Import.Legacy;

namespace Kilian.Import.Mapping;

/// <summary>What an old movement row becomes (research R8).</summary>
public enum MovementRowKind
{
    /// <summary>A purchase: a delivery to one storage place.</summary>
    Delivery,

    /// <summary>A move between two storage places.</summary>
    Transfer,

    /// <summary>A signed change of one storage place, booked as a correction.</summary>
    Correction,

    /// <summary>Not carried over; counted with its <see cref="SkipReason"/>.</summary>
    Skipped,
}

/// <summary>The kilian reason a row is carried over with (research R8). Mapped to ids by the writer.</summary>
public enum MovementReasonKey
{
    /// <summary>"Einkauf", the fixed purchase reason.</summary>
    Purchase,

    /// <summary>"Umlagerung", the fixed transfer reason.</summary>
    Transfer,

    /// <summary>"Verkauf", the fixed sale reason, used by corrections with a sales place.</summary>
    Sale,

    /// <summary>"Korrektur (Altsystem)", the reason the import creates for every other correction.</summary>
    LegacyCorrection,
}

/// <summary>Why a row is not carried over.</summary>
public enum SkipReason
{
    /// <summary>The old <c>amount</c> is NULL.</summary>
    NoAmount,

    /// <summary>The amount is 0.</summary>
    ZeroAmount,

    /// <summary>The source and the destination are the same place.</summary>
    SamePlace,

    /// <summary>Both places are bookkeeping places; no stock of a real place changes.</summary>
    BookkeepingOnly,
}

/// <summary>
/// One old movement row after classification. Source and destination are normalised: a negative amount swaps them and makes the
/// amount positive. <see cref="PlaceOldId"/> is the real place whose stock changes (the destination of a delivery, the place of a
/// correction); transfers have none, they use both places. <see cref="Quantity"/> is the positive amount for deliveries and transfers
/// and the signed change for corrections. Skipped rows have no normalised fields.
/// </summary>
/// <param name="Row">The old row.</param>
/// <param name="Kind">Delivery, transfer, correction or skipped.</param>
/// <param name="Reason">The reason; null for skipped rows.</param>
/// <param name="Skip">Why the row is skipped; null otherwise.</param>
/// <param name="FromOldId">The normalised source place.</param>
/// <param name="ToOldId">The normalised destination place.</param>
/// <param name="PlaceOldId">The real place whose stock changes, for deliveries and corrections.</param>
/// <param name="Quantity">The amount (deliveries, transfers) or the signed change (corrections); the old value, kept exactly.</param>
public sealed record MovementRowClass(
    LegacyMovementRow Row,
    MovementRowKind Kind,
    MovementReasonKey? Reason,
    SkipReason? Skip,
    int? FromOldId,
    int? ToOldId,
    int? PlaceOldId,
    decimal? Quantity);

/// <summary>
/// Classifies the old movement rows into kilian's movement kinds (research R8, table in the research document). Pure: no database, no
/// findings. The stock effect of a classified row is given by <see cref="Effects"/>.
/// </summary>
public static class MovementClassifier
{
    /// <summary>Classifies one row.</summary>
    /// <param name="row">The old row.</param>
    /// <returns>The classification; skipped rows carry the reason.</returns>
    public static MovementRowClass Classify(LegacyMovementRow row)
    {
        if (row.Amount is not { } amount)
        {
            return Skipped(row, SkipReason.NoAmount);
        }

        if (amount == 0m)
        {
            return Skipped(row, SkipReason.ZeroAmount);
        }

        // A negative amount is the same movement in the other direction.
        var (from, to, quantity) = amount < 0m
            ? (row.ToOldId, row.FromOldId, -amount)
            : (row.FromOldId, row.ToOldId, amount);

        if (from == to)
        {
            return Skipped(row, SkipReason.SamePlace);
        }

        var fromBookkeeping = BookkeepingPlaces.Contains(from);
        var toBookkeeping = BookkeepingPlaces.Contains(to);
        if (fromBookkeeping && toBookkeeping)
        {
            return Skipped(row, SkipReason.BookkeepingOnly);
        }

        if (!fromBookkeeping && !toBookkeeping)
        {
            return new MovementRowClass(row, MovementRowKind.Transfer, MovementReasonKey.Transfer, null, from, to, null, quantity);
        }

        if (from == BookkeepingPlaces.Purchase)
        {
            return new MovementRowClass(row, MovementRowKind.Delivery, MovementReasonKey.Purchase, null, from, to, to, quantity);
        }

        if (to == BookkeepingPlaces.Purchase || to == BookkeepingPlaces.Correction)
        {
            // Real → Einkauf or real → Korrektur: the real place loses stock.
            return Correction(row, from, to, -quantity, MovementReasonKey.LegacyCorrection);
        }

        if (from == BookkeepingPlaces.Correction)
        {
            return Correction(row, from, to, quantity, MovementReasonKey.LegacyCorrection);
        }

        if (to == BookkeepingPlaces.Sale || to == BookkeepingPlaces.ShoeppingSale)
        {
            // Real → Verkauf or Shöpping Verkauf: a sale takes stock away.
            return Correction(row, from, to, -quantity, MovementReasonKey.Sale);
        }

        // Verkauf or Shöpping Verkauf → real: a sale that is taken back puts stock back.
        return Correction(row, from, to, quantity, MovementReasonKey.Sale);
    }

    /// <summary>Classifies every row, in the order of the input.</summary>
    /// <param name="rows">The old rows.</param>
    /// <returns>One classification per row.</returns>
    public static IReadOnlyList<MovementRowClass> ClassifyAll(IEnumerable<LegacyMovementRow> rows) =>
        rows.Select(Classify).ToList();

    /// <summary>
    /// The stock change a classified row books: a delivery adds to its place, a transfer takes from the source and adds to the
    /// destination, a correction changes its place by the signed quantity. Skipped rows book nothing.
    /// </summary>
    /// <param name="row">The classified row.</param>
    /// <returns>The place and the signed change of each stock pair the row touches.</returns>
    public static IEnumerable<(int Place, decimal Delta)> Effects(MovementRowClass row)
    {
        switch (row.Kind)
        {
            case MovementRowKind.Delivery:
                yield return (row.ToOldId!.Value, row.Quantity!.Value);
                break;
            case MovementRowKind.Transfer:
                yield return (row.FromOldId!.Value, -row.Quantity!.Value);
                yield return (row.ToOldId!.Value, row.Quantity!.Value);
                break;
            case MovementRowKind.Correction:
                yield return (row.PlaceOldId!.Value, row.Quantity!.Value);
                break;
        }
    }

    private static MovementRowClass Skipped(LegacyMovementRow row, SkipReason reason) =>
        new(row, MovementRowKind.Skipped, null, reason, null, null, null, null);

    private static MovementRowClass Correction(LegacyMovementRow row, int from, int to, decimal change, MovementReasonKey reason)
    {
        var place = BookkeepingPlaces.Contains(from) ? to : from;
        return new MovementRowClass(row, MovementRowKind.Correction, reason, null, from, to, place, change);
    }
}
