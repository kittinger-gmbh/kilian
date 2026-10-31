using Kilian.Api.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Articles;

/// <summary>
/// Hands out the generated custom EANs (research R5) from the sequence <c>CustomEanNumbers</c>. The sequence has no cache and does not cycle,
/// so a number is never handed out twice, not even after the EAN or its article was removed again.
/// </summary>
public static class CustomEans
{
    /// <summary>SQL Server error: the sequence has reached its maximum value and does not cycle.</summary>
    private const int SequenceExhausted = 11728;

    /// <summary>The next free custom EAN, or <c>null</c> when the sequence is exhausted. Runs in the current transaction.</summary>
    public static async Task<string?> NextAsync(KilianDbContext db, CancellationToken cancellationToken)
    {
        while (true)
        {
            int number;
            try
            {
                // Enumerated as it is: SingleAsync would wrap the statement in a subquery, where NEXT VALUE FOR is not allowed.
                number = (await db.Database.SqlQueryRaw<int>("SELECT NEXT VALUE FOR CustomEanNumbers AS [Value]").ToListAsync(cancellationToken)).Single();
            }
            catch (SqlException exception) when (exception.Number == SequenceExhausted)
            {
                return null;
            }

            // A user can have typed this exact custom EAN on another article; that number is skipped.
            var ean = Ean.BuildCustom(number);
            if (!await db.ArticleEans.AsNoTracking().AnyAsync(e => e.Ean == ean, cancellationToken))
            {
                return ean;
            }
        }
    }
}
