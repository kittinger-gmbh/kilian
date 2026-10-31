namespace Kilian.Api.Articles;

/// <summary>
/// Article endpoints (data-model.md, contracts/openapi.yaml). The routes are added by the user story tasks.
/// </summary>
public static class ArticleEndpoints
{
    public static IEndpointRouteBuilder MapArticles(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/articles");

        return endpoints;
    }
}
