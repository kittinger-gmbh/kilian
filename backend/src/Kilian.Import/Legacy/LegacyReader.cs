using System.Globalization;
using Microsoft.Data.SqlClient;

namespace Kilian.Import.Legacy;

/// <summary>
/// Reads exactly the tables and columns of data-model "Legacy schema read" from a restored legacy database. The schema
/// is checked first; a missing table or column throws <see cref="LegacyPreconditionException"/> before anything is read.
/// Plain queries only: no views, functions or procedures.
/// </summary>
public static class LegacyReader
{
    /// <summary>The columns read, per table. Anything else in the backup is ignored.</summary>
    private static readonly IReadOnlyDictionary<string, string[]> RequiredColumns = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["taxRates"] = ["taxRateId", "taxRate"],
        ["accounts"] = ["accountId", "taxRate"],
        ["vendor"] = ["vendorID", "label", "calculation"],
        ["category"] = ["categoryID", "parent", "label", "account"],
        ["article"] = ["articleID", "ean", "manufArt", "label", "vendor", "price_buy", "price_sell", "category", "timestamp"],
        ["location"] = ["locationID", "label", "barcode"],
        ["stock"] = ["stockID", "articleID", "locationIn", "locationOut", "amount", "timestamp", "comment", "usr"],
        ["inventory"] = ["articleID", "price", "timestamp"],
    };

    /// <summary>Reads the legacy data from the restored database.</summary>
    /// <param name="connectionString">The connection string of the restored database.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>All rows of the read tables, ordered by old id.</returns>
    /// <exception cref="LegacyPreconditionException">A required table or column is missing (FR-020).</exception>
    public static async Task<LegacyData> ReadAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await CheckSchemaAsync(connection, cancellationToken);

        return new LegacyData(
            TaxRates: await QueryAsync(
                connection,
                "SELECT [taxRateId], [taxRate] FROM [taxRates] ORDER BY [taxRateId]",
                reader => new LegacyTaxRate(reader.GetInt32(0), reader.GetInt32(1)),
                cancellationToken),
            Accounts: await QueryAsync(
                connection,
                "SELECT [accountId], [taxRate] FROM [accounts] ORDER BY [accountId]",
                reader => new LegacyAccount(ParseAccountNumber(NullableString(reader, 0)), NullableInt(reader, 1)),
                cancellationToken),
            Vendors: await QueryAsync(
                connection,
                "SELECT [vendorID], [label], [calculation] FROM [vendor] ORDER BY [vendorID]",
                reader => new LegacyVendor(reader.GetInt32(0), NullableString(reader, 1) ?? "", NullableDecimal(reader, 2)),
                cancellationToken),
            Categories: await QueryAsync(
                connection,
                "SELECT [categoryID], [parent], [label], [account] FROM [category] ORDER BY [categoryID]",
                reader => new LegacyCategory(
                    reader.GetInt32(0),
                    NullableInt(reader, 1),
                    NullableString(reader, 2) ?? "",
                    ParseAccountNumber(NullableString(reader, 3))),
                cancellationToken),
            Articles: await QueryAsync(
                connection,
                "SELECT [articleID], [ean], [manufArt], [label], [vendor], [price_buy], [price_sell], [category], [timestamp] "
                    + "FROM [article] ORDER BY [articleID]",
                reader => new LegacyArticle(
                    reader.GetInt32(0),
                    NullableString(reader, 1),
                    NullableString(reader, 2),
                    NullableString(reader, 3) ?? "",
                    NullableInt(reader, 4),
                    NullableInt(reader, 7),
                    NullableDecimal(reader, 5),
                    NullableDecimal(reader, 6),
                    reader.GetDateTime(8)),
                cancellationToken),
            Locations: await QueryAsync(
                connection,
                "SELECT [locationID], [label], [barcode] FROM [location] ORDER BY [locationID]",
                reader =>
                {
                    var id = reader.GetInt32(0);
                    return new LegacyLocation(id, NullableString(reader, 1), NullableString(reader, 2), BookkeepingPlaces.Contains(id));
                },
                cancellationToken),
            Movements: await QueryAsync(
                connection,
                "SELECT [stockID], [articleID], [locationIn], [locationOut], [amount], [timestamp], [comment], [usr] "
                    + "FROM [stock] ORDER BY [stockID]",
                reader => new LegacyMovementRow(
                    reader.GetInt32(0),
                    reader.GetInt32(1),
                    reader.GetInt32(3),
                    reader.GetInt32(2),
                    NullableDecimal(reader, 4),
                    reader.GetDateTime(5),
                    NullableString(reader, 6),
                    NullableString(reader, 7)),
                cancellationToken),
            StocktakePrices: await QueryAsync(
                connection,
                "SELECT [articleID], [price], [timestamp] FROM [inventory] WHERE [price] > 0 ORDER BY [articleID], [timestamp]",
                reader => new LegacyStocktakePrice(reader.GetInt32(0), reader.GetDecimal(1), reader.GetDateTime(2)),
                cancellationToken));
    }

    private static async Task CheckSchemaAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        var present = await QueryAsync(
            connection,
            "SELECT [TABLE_NAME], [COLUMN_NAME] FROM [INFORMATION_SCHEMA].[COLUMNS]",
            reader => $"{reader.GetString(0)}.{reader.GetString(1)}",
            cancellationToken);
        var presentSet = new HashSet<string>(present, StringComparer.OrdinalIgnoreCase);

        var missing = RequiredColumns
            .SelectMany(pair => pair.Value.Select(column => $"{pair.Key}.{column}"))
            .Where(entry => !presentSet.Contains(entry))
            .ToList();
        if (missing.Count > 0)
        {
            throw new LegacyPreconditionException(missing);
        }
    }

    private static async Task<List<T>> QueryAsync<T>(
        SqlConnection connection,
        string sql,
        Func<SqlDataReader, T> map,
        CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 600 };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<T>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    private static int? NullableInt(SqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetInt32(ordinal);

    private static decimal? NullableDecimal(SqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetDecimal(ordinal);

    private static string? NullableString(SqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    /// <summary>Accounts are stored as <c>char(4)</c>; the padding is removed. Anything not numeric is null.</summary>
    private static int? ParseAccountNumber(string? value) =>
        int.TryParse(value?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
}
