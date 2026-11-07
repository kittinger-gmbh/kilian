namespace Kilian.Api.Inventory;

/// <summary>
/// Inventory entry and scan endpoints (<c>/api/inventory-runs/{id}/entries</c>, <c>/scans</c>, <c>/lookup</c>, contracts/openapi.yaml). The
/// group is mapped now; the routes are added with the user stories.
/// </summary>
public static class InventoryEntryEndpoints
{
    public static IEndpointRouteBuilder MapInventoryEntries(this IEndpointRouteBuilder endpoints)
    {
        _ = endpoints.MapGroup("/api/inventory-runs");
        return endpoints;
    }
}
