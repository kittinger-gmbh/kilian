namespace Kilian.Api.Inventory;

/// <summary>
/// Inventory run endpoints (<c>/api/inventory-runs</c>, contracts/openapi.yaml). The group is mapped now; the run routes (list, create,
/// update, close, reopen, booking, history) are added with the user stories.
/// </summary>
public static class InventoryRunEndpoints
{
    public static IEndpointRouteBuilder MapInventoryRuns(this IEndpointRouteBuilder endpoints)
    {
        _ = endpoints.MapGroup("/api/inventory-runs");
        return endpoints;
    }
}
