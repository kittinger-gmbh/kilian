using System.Text.Json;
using Kilian.Api.Hosting;

namespace Kilian.Api.Inventory;

/// <summary>
/// The body of <c>POST …/scans</c>: the client-created entry id and the EAN as scanned. Read by hand (see <see cref="InventoryEntryEndpoints"/>)
/// so that a missing or invalid value is a field error code. The EAN is checked and normalised by the endpoint, not here.
/// </summary>
public sealed record InventoryScanInput(Guid EntryId, string Ean)
{
    /// <summary>The longest EAN text accepted before normalisation (the contract's <c>maxLength</c>).</summary>
    public const int EanMaxLength = 50;

    /// <summary>Reads the body. Field errors: <c>required</c>, <c>invalidEntryId</c> and <c>tooLong</c> (contract data-model "Validation codes").</summary>
    public static bool TryRead(JsonElement root, out InventoryScanInput? input, out Dictionary<string, string[]> errors)
    {
        errors = [];
        var entryText = JsonBody.GetString(root, "entryId");
        var entryId = Guid.Empty;
        if (entryText is null)
        {
            errors["entryId"] = ["required"];
        }
        else if (!Guid.TryParse(entryText, out entryId))
        {
            errors["entryId"] = ["invalidEntryId"];
        }

        var ean = JsonBody.GetString(root, "ean");
        if (string.IsNullOrWhiteSpace(ean))
        {
            errors["ean"] = ["required"];
        }
        else if (ean.Length > EanMaxLength)
        {
            errors["ean"] = ["tooLong"];
        }

        input = errors.Count == 0 ? new InventoryScanInput(entryId, ean!) : null;
        return errors.Count == 0;
    }
}
