using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// Seeds the fiscalization fixtures (feature 012, T006) with SQL, so the schema tests see the database's own rules. Builds on
/// <see cref="PosTestData"/> for locations, registers, days and sales. The printer model <c>TSP143</c>, the transaction kinds 5 to 9 and the
/// fiscal tables do not exist yet, so the helpers insert them with SQL and take the numeric values as parameters.
/// </summary>
public static class FiscalTestData
{
    /// <summary>A register with its fiscal state and a receipt printer, with the queue set (the state of "in operation").</summary>
    public sealed record FiscalRegister(Guid RegisterId, Guid QueueId, Guid ReceiptPrinterId, Guid ProfileVersionId);

    private static int _lastAccountNumber = 2499;

    /// <summary>The next asset account number of the fiscal tests (2500 upwards, unique within the database).</summary>
    private static short NextAccountNumber() => (short)Interlocked.Increment(ref _lastAccountNumber);

    /// <summary>A register on its own location with an asset account (state row included, no printer, no queue).</summary>
    public static async Task<Guid> SeedRegisterAsync(KilianFactory factory, string name)
    {
        var account = await PosTestData.SeedAssetAccountAsync(factory, NextAccountNumber());
        var location = await PosTestData.SeedLocationAsync(factory, $"Lager {name}");
        return await PosTestData.SeedRegisterAsync(factory, location, account, name);
    }

    /// <summary>A printer row with the given model (0 = label, 1 = receipt, <c>TSP143</c>) and default flag, plus its state row (SQL).</summary>
    public static async Task<Guid> SeedPrinterAsync(KilianFactory factory, string name, byte model, bool isDefault = false)
    {
        var id = await PosTestData.ExecuteInsertAsync(
            factory,
            "INSERT INTO Printers (Id, Name, Model, IsDefault) VALUES (@id, @name, @model, @default)",
            ("@id", Guid.NewGuid()), ("@name", name), ("@model", model), ("@default", isDefault));
        await PosTestData.ExecuteAsync(factory, "INSERT INTO PrinterStates (PrinterId) VALUES (@id)", ("@id", id));
        return id;
    }

    /// <summary>A receipt printer ("Bondrucker", model <c>TSP143</c>) with a unique name.</summary>
    public static Task<Guid> SeedReceiptPrinterAsync(KilianFactory factory, string name) =>
        SeedPrinterAsync(factory, name, model: 1);

    /// <summary>One version of the company profile (SQL), with the data of a complete profile.</summary>
    public static Task<Guid> SeedCompanyProfileVersionAsync(KilianFactory factory, string name) =>
        PosTestData.ExecuteInsertAsync(
            factory,
            "INSERT INTO CompanyProfileVersions (Id, Name, Street, PostalCode, Town, Country, CreatedAt, CreatedById, CreatedByName) " +
            "VALUES (@id, @name, N'Hauptstraße 1', '1010', N'Wien', N'Österreich', SYSDATETIMEOFFSET(), @by, 'Test')",
            ("@id", Guid.NewGuid()), ("@name", name), ("@by", Guid.NewGuid()));

    /// <summary>
    /// The single company profile row with the given <paramref name="id"/> (SQL). Any existing row is removed first, so the call also tests
    /// whether the id is accepted.
    /// </summary>
    public static async Task SeedCompanyProfileAsync(KilianFactory factory, byte id, Guid versionId)
    {
        await PosTestData.ExecuteAsync(factory, "DELETE FROM CompanyProfile");
        await PosTestData.ExecuteAsync(
            factory,
            "INSERT INTO CompanyProfile (Id, Name, Street, PostalCode, Town, Country, CurrentVersionId) " +
            "VALUES (@id, N'Kilian Test GmbH', N'Hauptstraße 1', '1010', N'Wien', N'Österreich', @v)",
            ("@id", id), ("@v", versionId));
    }

    /// <summary>
    /// A register that is in operation: a receipt printer and a fiscal queue set on the register, and a <c>RegisterFiscalStates</c> row with
    /// status "in operation" (2) and no pending receipts.
    /// </summary>
    public static async Task<FiscalRegister> SeedFiscalizedRegisterAsync(KilianFactory factory, string name)
    {
        var registerId = await SeedRegisterAsync(factory, name);
        return await FiscalizeAsync(factory, registerId);
    }

    /// <summary>
    /// Puts an existing register (state row included) in operation (feature 012, T058): a receipt printer and a fiscal queue on the register, a
    /// <c>RegisterFiscalStates</c> row with status <paramref name="status"/> (default "in operation", 2) and no pending receipts, and a company profile that
    /// the gate can snapshot (<see cref="EnsureCompanyProfileAsync"/>). The tests of the point of sale call this for every register they sell on, so that the
    /// gate of <c>FiscalGate</c> lets them through; the assertions of those suites stay as they were.
    /// </summary>
    /// <param name="status">0 not fiscalized (no state row is better: pass <c>null</c> there), 1 connected, 2 in operation, 3 stopped.</param>
    /// <param name="cashBox">The Kassen-ID of the register; <c>null</c> leaves it unset (the response parser then accepts any).</param>
    /// <param name="withPrinter">Whether a receipt printer is chosen.</param>
    public static async Task<FiscalRegister> FiscalizeAsync(KilianFactory factory, Guid registerId, byte? status = 2, string? cashBox = null, bool withPrinter = true)
    {
        var printerId = withPrinter ? await SeedReceiptPrinterAsync(factory, $"Bondrucker {Guid.NewGuid():N}") : Guid.Empty;
        var queueId = Guid.NewGuid();
        var versionId = await EnsureCompanyProfileAsync(factory);
        await PosTestData.ExecuteAsync(
            factory,
            "UPDATE Registers SET ReceiptPrinterId = @p, FiscalQueueId = @q, CashBoxIdentification = @c WHERE Id = @r",
            ("@r", registerId), ("@p", withPrinter ? (object)printerId : DBNull.Value), ("@q", queueId), ("@c", (object?)cashBox ?? DBNull.Value));
        if (status is { } value)
        {
            await PosTestData.ExecuteAsync(
                factory,
                "INSERT INTO RegisterFiscalStates (RegisterId, Status, PendingCount) VALUES (@r, @s, 0)",
                ("@r", registerId), ("@s", value));
        }

        return new FiscalRegister(registerId, queueId, printerId, versionId);
    }

    /// <summary>
    /// The current company profile version (SQL), created with a complete profile when there is none yet. Safe to call concurrently: a second insert of the
    /// single row is ignored. Returns the id of the version the profile points to.
    /// </summary>
    public static async Task<Guid> EnsureCompanyProfileAsync(KilianFactory factory)
    {
        var versionId = Guid.NewGuid();
        await PosTestData.ExecuteAsync(
            factory,
            "IF NOT EXISTS (SELECT 1 FROM CompanyProfile) BEGIN TRY " +
            "INSERT INTO CompanyProfileVersions (Id, Name, Street, PostalCode, Town, Country, CreatedAt, CreatedById, CreatedByName) " +
            "VALUES (@v, N'Kilian Test GmbH', N'Hauptstraße 1', '1010', N'Wien', N'Österreich', SYSDATETIMEOFFSET(), @by, 'Test'); " +
            "INSERT INTO CompanyProfile (Id, Name, Street, PostalCode, Town, Country, CurrentVersionId) " +
            "VALUES (1, N'Kilian Test GmbH', N'Hauptstraße 1', '1010', N'Wien', N'Österreich', @v) END TRY BEGIN CATCH END CATCH",
            ("@v", versionId), ("@by", Guid.NewGuid()));
        return await PosTestData.ScalarAsync<Guid>(factory, "SELECT CurrentVersionId FROM CompanyProfile");
    }

    /// <summary>
    /// A journal entry of any kind (SQL), so the kinds 5 to 9 can be written: kinds 1 to 4 with <paramref name="dayId"/>, kinds 5 to 9 without.
    /// The reason is set for deposits and withdrawals only.
    /// </summary>
    public static Task<Guid> InsertTransactionAsync(KilianFactory factory, Guid registerId, int number, byte kind, Guid? dayId, decimal amount) =>
        PosTestData.ExecuteInsertAsync(
            factory,
            "INSERT INTO RegisterTransactions (Id, RegisterId, Number, Kind, DayId, RecordedAt, RecordedById, RecordedByName, Amount, BalanceAfter, Reason) " +
            "VALUES (@id, @r, @n, @k, @d, SYSDATETIMEOFFSET(), @by, 'Test', @amount, 0, @reason)",
            ("@id", Guid.NewGuid()),
            ("@r", registerId),
            ("@n", number),
            ("@k", kind),
            ("@d", (object?)dayId ?? DBNull.Value),
            ("@by", Guid.NewGuid()),
            ("@amount", amount),
            ("@reason", kind is 3 or 4 ? (object)"Test" : DBNull.Value));

    /// <summary>A fiscal receipt row of a transaction (SQL); the status and the Belegnummer are as given.</summary>
    public static Task<Guid> SeedFiscalReceiptAsync(
        KilianFactory factory,
        Guid transactionId,
        Guid registerId,
        Guid queueId,
        Guid profileVersionId,
        int number,
        byte status = 0,
        string? receiptIdentification = null) =>
        PosTestData.ExecuteInsertAsync(
            factory,
            "INSERT INTO FiscalReceipts (TransactionId, RegisterId, QueueId, Number, ReceiptCase, RegisterName, CompanyProfileVersionId, Status, " +
            "ReceiptIdentification) VALUES (@id, @r, @q, @n, 1, 'Kasse Test', @v, @s, @ident)",
            ("@id", transactionId),
            ("@r", registerId),
            ("@q", queueId),
            ("@n", number),
            ("@v", profileVersionId),
            ("@s", status),
            ("@ident", (object?)receiptIdentification ?? DBNull.Value));

    /// <summary>
    /// A pending fiscal receipt with its frozen <c>Normal</c> request, as a recorder inserts them (SQL): a null receipt (kind 6) or a start receipt
    /// (kind 5, set <paramref name="kind"/>) of the register's queue with the given number, a body and the open request row. The register's
    /// <c>PendingCount</c> is raised by one, like the recorders do.
    /// </summary>
    public static async Task<PendingReceipt> SeedPendingReceiptAsync(
        KilianFactory factory,
        FiscalRegister register,
        int number,
        string? body = null,
        byte kind = 6,
        DateTimeOffset? handedOutAt = null,
        short? httpStatus = null)
    {
        var transactionId = await InsertTransactionAsync(factory, register.RegisterId, number, kind, dayId: null, amount: 0m);
        await SeedFiscalReceiptAsync(factory, transactionId, register.RegisterId, register.QueueId, register.ProfileVersionId, number);
        var requestBody = body ?? $$"""{"ftQueueID":"{{register.QueueId:D}}","ftCashBoxID":"00000000-0000-0000-0000-000000000000","ftReceiptCase":4707422694881124352,"cbReceiptReference":"{{transactionId:D}}","n":{{number}}}""";
        await PosTestData.ExecuteAsync(
            factory,
            "INSERT INTO FiscalRequests (OperationId, TransactionId, Mode, Body, BodyHash, CreatedAt, HandedOutAt, HttpStatus) " +
            "VALUES (@op, @t, 1, @body, HASHBYTES('SHA2_256', CAST(@body AS varchar(max))), SYSDATETIMEOFFSET(), @handed, @status)",
            ("@op", transactionId), ("@t", transactionId), ("@body", requestBody),
            ("@handed", (object?)handedOutAt ?? DBNull.Value), ("@status", (object?)httpStatus ?? DBNull.Value));
        await PosTestData.ExecuteAsync(
            factory,
            "UPDATE RegisterFiscalStates SET PendingCount = PendingCount + 1 WHERE RegisterId = @r",
            ("@r", register.RegisterId));
        return new PendingReceipt(transactionId, number, requestBody);
    }

    /// <summary>A pending receipt as seeded by <see cref="SeedPendingReceiptAsync"/>: the transaction id is also the operation id (Normal mode).</summary>
    public sealed record PendingReceipt(Guid TransactionId, int Number, string Body)
    {
        public Guid OperationId => TransactionId;
    }

    /// <summary>A card payment of a register in the given status (SQL); 2 = running (active), 5 = succeeded.</summary>
    public static Task<Guid> InsertCardPaymentAsync(KilianFactory factory, Guid registerId, byte status) =>
        PosTestData.ExecuteInsertAsync(
            factory,
            "INSERT INTO CardPayments (Id, RegisterId, TerminalName, SaleId, SaleRequest, Total, CashPart, Amount, Status, StartedAt, Deadline, " +
            "StartedById, StartedByName) VALUES (@id, @r, N'T', @s, N'{}', 5, 0, 5, @status, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET(), @by, N'Test')",
            ("@id", Guid.NewGuid()), ("@r", registerId), ("@s", Guid.NewGuid()), ("@by", Guid.NewGuid()), ("@status", status));

    /// <summary>A fiscal outage of a register (SQL), a device failure, with the given end (<c>null</c> = open).</summary>
    public static Task<Guid> SeedOutageAsync(KilianFactory factory, Guid registerId, DateTimeOffset startedAt, DateTimeOffset? endedAt) =>
        PosTestData.ExecuteInsertAsync(
            factory,
            "INSERT INTO FiscalOutages (Id, RegisterId, Kind, StartedAt, EndedAt, AffectedCount) VALUES (@id, @r, 1, @s, @e, 0)",
            ("@id", Guid.NewGuid()),
            ("@r", registerId),
            ("@s", startedAt),
            ("@e", (object?)endedAt ?? DBNull.Value));

    /// <summary>A print job row (SQL), in the table <c>PrintJobs</c> (renamed from <c>LabelPrintJobs</c>).</summary>
    public static Task<Guid> InsertPrintJobAsync(
        KilianFactory factory,
        byte kind,
        string? items,
        byte[]? itemsHash,
        int articleCount,
        int labelCount,
        byte[]? document,
        Guid? printerId) =>
        PosTestData.ExecuteInsertAsync(
            factory,
            "INSERT INTO PrintJobs (Id, CreatedAt, ActorId, Items, ItemsHash, ArticleCount, LabelCount, Status, PrinterId, Kind, Document) " +
            "VALUES (@id, SYSDATETIMEOFFSET(), 'test', @items, CAST(@hash AS binary(32)), @articles, @labels, 0, @printer, @kind, CAST(@doc AS varbinary(max)))",
            ("@id", Guid.NewGuid()),
            ("@items", (object?)items ?? DBNull.Value),
            ("@hash", (object?)itemsHash ?? DBNull.Value),
            ("@articles", articleCount),
            ("@labels", labelCount),
            ("@printer", (object?)printerId ?? DBNull.Value),
            ("@kind", kind),
            ("@doc", (object?)document ?? DBNull.Value));

    /// <summary>The SHA-256 length of a body hash (<c>binary(32)</c>), zero-filled, for test rows.</summary>
    public static byte[] ZeroHash() => new byte[32];
}
