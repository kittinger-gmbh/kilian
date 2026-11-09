using System.Globalization;
using System.Text;

namespace Kilian.Import.Legacy;

/// <summary>
/// The four bookkeeping places of the old system (research R10). They are fixed by id in its procedures (sales are booked to 2 and 44,
/// inventory corrections to 3, purchases come from 1), so they are never stock locations. Their labels are checked against the
/// expected ones: a different label means the old database is not the one this import knows (precondition error).
/// </summary>
public static class BookkeepingPlaces
{
    /// <summary>Einkauf: the purchases.</summary>
    public const int Purchase = 1;

    /// <summary>Verkauf: the sales.</summary>
    public const int Sale = 2;

    /// <summary>Korrektur: the inventory corrections.</summary>
    public const int Correction = 3;

    /// <summary>Shöpping Verkauf: the sales of the shop.</summary>
    public const int ShoeppingSale = 44;

    /// <summary>The bookkeeping place ids, ascending.</summary>
    public static readonly IReadOnlyList<int> Ids = [Purchase, Sale, Correction, ShoeppingSale];

    private static readonly IReadOnlyDictionary<int, string> ExpectedLabels = new Dictionary<int, string>
    {
        [Purchase] = "Einkauf",
        [Sale] = "Verkauf",
        [Correction] = "Korrektur",
        [ShoeppingSale] = "Shöpping Verkauf",
    };

    /// <summary>Whether the id is one of the bookkeeping places.</summary>
    /// <param name="id">The old <c>locationID</c>.</param>
    public static bool Contains(int id) => Ids.Contains(id);

    /// <summary>
    /// Checks that each bookkeeping place exists with its expected label (trimmed, ignoring case).
    /// </summary>
    /// <param name="locations">All old places.</param>
    /// <exception cref="LegacyPreconditionException">A bookkeeping place is missing or has another label; nothing may be imported.</exception>
    public static void VerifyLabels(IEnumerable<LegacyLocation> locations)
    {
        var byId = locations.ToDictionary(location => location.OldId);
        foreach (var (id, expected) in ExpectedLabels)
        {
            if (!byId.TryGetValue(id, out var location))
            {
                throw new LegacyPreconditionException(
                    string.Format(CultureInfo.InvariantCulture, "Die alte Datenbank hat keinen Lagerort {0} (\"{1}\").", id, expected));
            }

            var label = (location.Label ?? string.Empty).Trim().Normalize(NormalizationForm.FormC);
            if (!string.Equals(label, expected, StringComparison.OrdinalIgnoreCase))
            {
                throw new LegacyPreconditionException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Der Lagerort {0} heißt \"{1}\", erwartet wird \"{2}\".",
                        id,
                        location.Label ?? string.Empty,
                        expected));
            }
        }
    }
}
