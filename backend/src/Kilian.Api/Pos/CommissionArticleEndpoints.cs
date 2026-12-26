using Kilian.Api.Auth;
using Kilian.Api.Categories;
using Kilian.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

/// <summary>
/// <c>listCommissionArticles</c> (feature 017, T042; FR-021 to FR-023, research R10): the data of the till's "Kommissionsware" dialog in one
/// query. The subcategories are the rule of <see cref="CommissionCategory.IsCommissionExpression"/>; only active subcategories and active
/// articles count. Groups are sorted by the subcategory's name and their articles by name, both by the database collation (ignoring
/// capitalisation). Permission <c>pos.sell</c>, as the other sale operations.
/// </summary>
public static class CommissionArticleEndpoints
{
    /// <summary>Maps <c>GET /api/pos/commission-articles</c>; the route is outside the register group because it is not register-bound.</summary>
    public static void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/api/pos/commission-articles", List)
            .WithName("listCommissionArticles")
            .WithSummary("The subcategories and articles of the till's \"Kommissionsware\" dialog (FR-021 to FR-023)")
            .Produces<IReadOnlyList<CommissionGroup>>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.PosSell);

    private static async Task<IResult> List(KilianDbContext db, CancellationToken cancellationToken)
    {
        // One statement: the active articles joined to their active commission subcategories (the rule in SQL) and to the parent category,
        // which the discount rule needs. Groups are formed in memory in the order of the first row, i.e. by the subcategory's name.
        var commissionSubcategories = db.Categories.AsNoTracking()
            .Where(CommissionCategory.IsCommissionExpression)
            .Where(c => c.IsActive);
        var rows = await (
                from a in db.Articles.AsNoTracking()
                where a.IsActive
                join c in commissionSubcategories on a.CategoryId equals c.Id
                join p in db.Categories.AsNoTracking() on c.ParentId equals p.Id
                orderby c.Name, c.Id, a.Name, a.Id
                select new { a, c, p })
            .ToListAsync(cancellationToken);

        var groups = rows
            .GroupBy(row => row.c.Id)
            .Select(group =>
            {
                var first = group.First().c;
                return new CommissionGroup(
                    first.Id,
                    first.Name,
                    group.Select(row =>
                    {
                        // The discount rule reads the parent of the category: attach the row's parent before asking it.
                        row.c.Parent = row.p;
                        return new CommissionArticle(row.a.Id, row.a.Name, row.a.SellingPrice, CustomerDiscountRule.IsEligible(row.c));
                    }).ToList());
            })
            .ToList();

        return Results.Ok(groups);
    }
}
