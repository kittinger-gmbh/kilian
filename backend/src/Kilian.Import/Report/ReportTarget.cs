using Microsoft.Data.SqlClient;

namespace Kilian.Import.Report;

/// <summary>The server and database name of the target, the only parts of the connection string the report shows (FR-007).</summary>
/// <param name="Server">The data source, for example <c>tcp:kilian.database.windows.net</c>.</param>
/// <param name="Database">The initial catalog.</param>
public sealed record ReportTarget(string Server, string Database)
{
    /// <summary>
    /// Takes the server and database name out of a connection string. The string itself is not kept.
    /// </summary>
    /// <param name="connectionString">The connection string of the target.</param>
    public static ReportTarget From(string connectionString)
    {
        try
        {
            var builder = new SqlConnectionStringBuilder(connectionString);
            return new ReportTarget(
                string.IsNullOrEmpty(builder.DataSource) ? "unbekannt" : builder.DataSource,
                string.IsNullOrEmpty(builder.InitialCatalog) ? "unbekannt" : builder.InitialCatalog);
        }
        catch (ArgumentException)
        {
            // The exception text may echo the string; it is dropped on purpose.
            return new ReportTarget("unbekannt", "unbekannt");
        }
    }
}
