using System.Globalization;
using System.Text.Json;
using Kilian.Api.Hosting;

namespace Kilian.Api.Inventory;

/// <summary>
/// The <c>InventoryRunInput</c> schema: the location and the Stichtag. Read by hand (see <see cref="InventoryRunEndpoints"/>) so that a
/// missing or invalid value is a field error code. A location id that is not a GUID becomes <see cref="Guid.Empty"/>, which matches no
/// location and so counts as <c>notFound</c>, like an unknown id.
/// </summary>
public sealed record InventoryRunInput(Guid LocationId, DateOnly InventoryDate)
{
    /// <summary>Reads the body. Field errors: <c>required</c> and <c>invalidDate</c> (contract data-model "Validation codes").</summary>
    public static bool TryRead(JsonElement root, out InventoryRunInput? input, out Dictionary<string, string[]> errors)
    {
        errors = [];
        var locationText = JsonBody.GetString(root, "locationId");
        if (locationText is null)
        {
            errors["locationId"] = ["required"];
        }

        var locationId = locationText is not null && Guid.TryParse(locationText, out var parsed) ? parsed : Guid.Empty;

        var dateText = JsonBody.GetString(root, "inventoryDate");
        var date = default(DateOnly);
        if (dateText is null)
        {
            errors["inventoryDate"] = ["required"];
        }
        else if (!DateOnly.TryParseExact(dateText, InventoryHistory.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            errors["inventoryDate"] = ["invalidDate"];
        }

        input = errors.Count == 0 ? new InventoryRunInput(locationId, date) : null;
        return errors.Count == 0;
    }
}
