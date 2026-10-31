namespace Kilian.Api.Stock;

/// <summary>Stock movement endpoints (<c>/api/stock-movements</c>). Handlers follow in the next tasks.</summary>
public static class StockMovementEndpoints
{
    public static IEndpointRouteBuilder MapStockMovements(this IEndpointRouteBuilder endpoints)
    {
        _ = endpoints.MapGroup("/api/stock-movements");
        return endpoints;
    }
}
