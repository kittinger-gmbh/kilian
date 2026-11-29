using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Data;

/// <summary>Recognises the SQL Server errors that the endpoints translate into 409 answers.</summary>
public static class SqlErrors
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;
    private const int ConstraintConflict = 547;

    /// <summary>Unique index (2601) or unique constraint (2627) violated.</summary>
    public static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation };

    /// <summary>True for a unique violation of the index (or constraint) named <paramref name="indexName"/>; SQL Server names it in the message.</summary>
    public static bool IsUniqueViolation(DbUpdateException exception, string indexName) =>
        IsUniqueViolation(exception) && exception.InnerException!.Message.Contains(indexName, StringComparison.Ordinal);

    /// <summary>A foreign key (or check) constraint conflicted with the statement (547), for example deleting a referenced row.</summary>
    public static bool IsForeignKeyViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: ConstraintConflict };
}
