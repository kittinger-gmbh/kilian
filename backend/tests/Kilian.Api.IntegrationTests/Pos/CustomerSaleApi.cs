using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Shared helpers of the customer sale tests (feature 015, US2): the sale request with <c>customer</c> and the line fields of
/// contracts/openapi.yaml (<c>SaleInput.customer</c>, <c>SaleLineInput.lineDiscountPercent</c>, <c>lineDiscountSource</c>,
/// <c>customerDiscountEligible</c>), and reads of the stored snapshot (<c>RegisterTransactions</c> customer columns, <c>RegisterSaleLines</c>
/// line columns, <c>Customers.LastSaleAt</c>) through SQL, so the database's own columns are what the tests see.
/// </summary>
internal static class CustomerSaleApi
{
    /// <summary>The stored <c>LineDiscountSource</c> values (data-model.md): 0 none, 1 entered, 2 customer default.</summary>
    public const byte SourceNone = 0;
    public const byte SourceEntered = 1;
    public const byte SourceCustomer = 2;

    /// <summary>The stored customer snapshot of a sale or cancellation (SQL): the link, the level snapshot and the default discount sum.</summary>
    public sealed record StoredSnapshot(Guid? CustomerId, string? LevelName, decimal? Percent, decimal? Amount, DateTimeOffset RecordedAt);

    /// <summary>One stored line with its customer fields (SQL): LineDiscountPercent is <c>null</c> when none was set.</summary>
    public sealed record StoredLine(int Position, decimal LineDiscount, decimal? Percent, byte Source, bool Eligible, decimal LineTotal);

    /// <summary>Adds the customer of the sale (the snapshot the till took at link time).</summary>
    public static JsonObject WithCustomer(JsonObject sale, Guid customerId, decimal percent, string? levelName = "Stammkunde")
    {
        sale["customer"] = new JsonObject
        {
            ["id"] = customerId.ToString(),
            ["discountPercent"] = JsonValue.Create(percent),
            ["discountLevelName"] = levelName is null ? null : JsonValue.Create(levelName),
        };
        return sale;
    }

    /// <summary>
    /// Adds the customer fields to a line: a default percent (<c>source customer</c>), an entered percent (<c>source entered</c>), and the
    /// eligibility recorded when the line was added. Omitted arguments are left out of the request.
    /// </summary>
    public static JsonObject WithCustomerFields(JsonObject line, decimal? percent = null, string? source = null, bool? eligible = null)
    {
        if (percent is { } p)
        {
            line["lineDiscountPercent"] = JsonValue.Create(p);
        }

        if (source is not null)
        {
            line["lineDiscountSource"] = source;
        }

        if (eligible is { } e)
        {
            line["customerDiscountEligible"] = e;
        }

        return line;
    }

    /// <summary>The 400 codes of a validation problem, flattened over all keys (the keys are <c>lines[i]</c>, <c>customer</c> …).</summary>
    public static string[] AllErrorCodes(JsonElement problem) =>
        problem.TryGetProperty("errors", out var errors)
            ? errors.EnumerateObject().SelectMany(p => p.Value.EnumerateArray()).Select(e => e.GetString()!).ToArray()
            : [];

    /// <summary>The stored customer snapshot of a transaction (SQL); <c>null</c> when the transaction does not exist.</summary>
    public static async Task<StoredSnapshot?> SnapshotAsync(KilianFactory factory, Guid transactionId)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT CustomerId, CustomerDiscountLevelName, CustomerDiscountPercent, CustomerDiscountAmount, RecordedAt " +
            "FROM RegisterTransactions WHERE Id = @t";
        command.Parameters.AddWithValue("@t", transactionId);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return null;
        }

        return new StoredSnapshot(
            reader.IsDBNull(0) ? null : reader.GetGuid(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetDecimal(2),
            reader.IsDBNull(3) ? null : reader.GetDecimal(3),
            reader.GetDateTimeOffset(4));
    }

    /// <summary>The stored lines of a transaction with their customer fields (SQL), in basket order.</summary>
    public static async Task<List<StoredLine>> LinesAsync(KilianFactory factory, Guid transactionId)
    {
        var rows = new List<StoredLine>();
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT Position, LineDiscount, LineDiscountPercent, LineDiscountSource, CustomerDiscountEligible, LineTotal " +
            "FROM RegisterSaleLines WHERE TransactionId = @t ORDER BY Position";
        command.Parameters.AddWithValue("@t", transactionId);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(new StoredLine(
                Convert.ToInt32(reader.GetValue(0)),
                reader.GetDecimal(1),
                reader.IsDBNull(2) ? null : reader.GetDecimal(2),
                reader.GetByte(3),
                reader.GetBoolean(4),
                reader.GetDecimal(5)));
        }

        return rows;
    }

    /// <summary>The customer's <c>LastSaleAt</c> (SQL); <c>null</c> when never set.</summary>
    public static async Task<DateTimeOffset?> LastSaleAtAsync(KilianFactory factory, Guid customerId)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT LastSaleAt FROM Customers WHERE Id = @c";
        command.Parameters.AddWithValue("@c", customerId);
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? null : (DateTimeOffset)value;
    }

    /// <summary>The number of transactions linked to the customer (SQL).</summary>
    public static Task<int> LinkedTransactionsAsync(KilianFactory factory, Guid customerId) =>
        PosTestData.ScalarAsync<int>(factory, "SELECT COUNT(*) FROM RegisterTransactions WHERE CustomerId = @c", ("@c", customerId));

    /// <summary>Anonymises a customer the way US5 does (SQL): personal data and card gone, the link stays on the sales.</summary>
    public static async Task AnonymiseAsync(KilianFactory factory, Guid customerId)
    {
        await PosTestData.ExecuteAsync(factory, "UPDATE CustomerCardNumbers SET CustomerId = NULL WHERE CustomerId = @id", ("@id", customerId));
        const string sql =
            "UPDATE Customers SET Status = 3, FirstName = NULL, LastName = NULL, Street = NULL, HouseNumber = NULL, Plz = NULL, " +
            "Place = NULL, Email = NULL, Phone = NULL, CardEan = NULL WHERE Id = @id";
        await PosTestData.ExecuteAsync(factory, sql, ("@id", customerId));
    }

    /// <summary>Sets the customer's status (SQL): 1 active, 2 deactivated.</summary>
    public static Task SetStatusAsync(KilianFactory factory, Guid customerId, byte status) =>
        PosTestData.ExecuteAsync(factory, "UPDATE Customers SET Status = @s WHERE Id = @id", ("@id", customerId), ("@s", status));

    /// <summary>The raw JSON of a sale or cancellation's line discount source name, for readable assertions.</summary>
    public static string SourceName(byte source) => source switch
    {
        SourceNone => "none",
        SourceEntered => "entered",
        SourceCustomer => "customer",
        _ => $"unknown({source})",
    };
}
