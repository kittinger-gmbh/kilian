using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// The database enforces the fiscalization rules whatever the code does (data-model.md, feature 012, T006). Written before the migration
/// <c>Fiscalization</c> (T010): the tables, columns and constraints do not exist yet, so these tests fail until then.
/// </summary>
public sealed class FiscalSchemaTests : IClassFixture<KilianFactory>
{
    private const int CheckViolation = 547;
    private const int ForeignKeyViolation = 547;
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    private readonly KilianFactory _factory;

    public FiscalSchemaTests(KilianFactory factory)
    {
        _factory = factory;
        // The factory creates the database; starting the host applies the migrations.
        _ = factory.CreateClient();
    }

    private static void AssertCheckViolation(SqlException exception) =>
        Assert.True(exception.Number == CheckViolation, $"Expected a check violation, got {exception.Number}: {exception.Message}");

    private static void AssertForeignKeyViolation(SqlException exception) =>
        Assert.True(exception.Number == ForeignKeyViolation, $"Expected a foreign key violation, got {exception.Number}: {exception.Message}");

    private static void AssertUnique(SqlException exception) =>
        Assert.True(
            exception.Number is UniqueIndexViolation or UniqueConstraintViolation,
            $"Expected a unique violation, got {exception.Number}: {exception.Message}");

    /// <summary>A name that is unique within the test database (names of registers and printers are unique).</summary>
    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}";

    private static DateOnly TestDay => new(2026, 11, 13);

    private async Task<Guid> SeedDayAsync(Guid registerId) =>
        await PosTestData.SeedDayAsync(_factory, registerId, TestDay);

    // RegisterTransactions: kinds, day rule, zero amounts and the one-start and one-stop rules.

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public async Task Kind_OutsideOneToNine_IsRefused(int kind)
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Art"));
        var dayId = await SeedDayAsync(registerId);

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            FiscalTestData.InsertTransactionAsync(_factory, registerId, 1, (byte)kind, dayId, 1m));

        AssertCheckViolation(exception);
    }

    [Theory]
    [InlineData(1, 9.90)]
    [InlineData(2, -9.90)]
    [InlineData(3, 10.00)]
    [InlineData(4, -10.00)]
    public async Task KindsOneToFour_NeedADay(int kind, decimal amount)
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Tag"));

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            FiscalTestData.InsertTransactionAsync(_factory, registerId, 1, (byte)kind, null, amount));

        AssertCheckViolation(exception);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public async Task KindsFiveToNine_HaveNoDay(int kind)
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Kein Tag"));
        var dayId = await SeedDayAsync(registerId);

        // A non-zero amount, so that only the day rule can refuse the row.
        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            FiscalTestData.InsertTransactionAsync(_factory, registerId, 1, (byte)kind, dayId, 1m));

        AssertCheckViolation(exception);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public async Task KindsFiveToNine_AcceptAZeroAmountWithoutADay(int kind)
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Sonder"));

        var transactionId = await FiscalTestData.InsertTransactionAsync(_factory, registerId, 1, (byte)kind, null, 0m);

        var stored = await PosTestData.ScalarAsync<byte>(
            _factory,
            "SELECT Kind FROM RegisterTransactions WHERE Id = @id",
            ("@id", transactionId));
        Assert.Equal((byte)kind, stored);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task KindsOneToFour_StillRefuseAZeroAmount(int kind)
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Null Betrag"));
        var dayId = await SeedDayAsync(registerId);

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            FiscalTestData.InsertTransactionAsync(_factory, registerId, 1, (byte)kind, dayId, 0m));

        AssertCheckViolation(exception);
    }

    [Fact]
    public async Task StartReceipt_IsUniquePerRegister()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Start einmal"));
        await FiscalTestData.InsertTransactionAsync(_factory, registerId, 1, kind: 5, dayId: null, amount: 0m);

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            FiscalTestData.InsertTransactionAsync(_factory, registerId, 2, kind: 5, dayId: null, amount: 0m));

        AssertUnique(exception);
    }

    [Fact]
    public async Task StopReceipt_IsUniquePerRegister()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Stop einmal"));
        await FiscalTestData.InsertTransactionAsync(_factory, registerId, 1, kind: 9, dayId: null, amount: 0m);

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            FiscalTestData.InsertTransactionAsync(_factory, registerId, 2, kind: 9, dayId: null, amount: 0m));

        AssertUnique(exception);
    }

    [Fact]
    public async Task StartReceipts_OfTwoRegisters_AreAccepted()
    {
        var first = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Start A"));
        var second = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Start B"));

        await FiscalTestData.InsertTransactionAsync(_factory, first, 1, kind: 5, dayId: null, amount: 0m);
        await FiscalTestData.InsertTransactionAsync(_factory, second, 1, kind: 5, dayId: null, amount: 0m);

        var count = await PosTestData.ScalarAsync<int>(
            _factory,
            "SELECT COUNT(*) FROM RegisterTransactions WHERE Kind = 5 AND RegisterId IN (@a, @b)",
            ("@a", first), ("@b", second));
        Assert.Equal(2, count);
    }

    // Registers: the fiscal queue, the receipt printer and the registration stamp.

    [Fact]
    public async Task FiscalQueueId_IsUniqueWhenSet()
    {
        var first = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Queue A"));
        var second = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Queue B"));
        var queueId = Guid.NewGuid();
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET FiscalQueueId = @q WHERE Id = @r", ("@r", first), ("@q", queueId));

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET FiscalQueueId = @q WHERE Id = @r", ("@r", second), ("@q", queueId)));

        AssertUnique(exception);
    }

    [Fact]
    public async Task FiscalQueueId_MayBeUnsetOnSeveralRegisters()
    {
        var first = await FiscalTestData.SeedRegisterAsync(_factory, Unique("ohne Queue A"));
        var second = await FiscalTestData.SeedRegisterAsync(_factory, Unique("ohne Queue B"));

        var count = await PosTestData.ScalarAsync<int>(
            _factory,
            "SELECT COUNT(*) FROM Registers WHERE Id IN (@a, @b) AND FiscalQueueId IS NULL",
            ("@a", first), ("@b", second));
        Assert.Equal(2, count);
    }

    [Fact]
    public async Task ReceiptPrinter_CannotBeDeletedWhileARegisterUsesIt()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, Unique("Bondrucker benutzt"));

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.ExecuteAsync(_factory, "DELETE FROM Printers WHERE Id = @p", ("@p", register.ReceiptPrinterId)));

        AssertForeignKeyViolation(exception);
    }

    [Fact]
    public async Task RegisterFonStamp_OnlyTheDateIsRefused()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Stempel Datum"));

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.ExecuteAsync(
                _factory,
                "UPDATE Registers SET FonRegisteredAt = SYSDATETIMEOFFSET() WHERE Id = @r",
                ("@r", registerId)));

        AssertCheckViolation(exception);
    }

    [Fact]
    public async Task RegisterFonStamp_AllThreeColumnsAreAccepted()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Stempel alle"));

        await PosTestData.ExecuteAsync(
            _factory,
            "UPDATE Registers SET FonRegisteredAt = SYSDATETIMEOFFSET(), FonRegisteredById = @by, FonRegisteredByName = 'Test' WHERE Id = @r",
            ("@r", registerId), ("@by", Guid.NewGuid()));

        var stamped = await PosTestData.ScalarAsync<int>(
            _factory,
            "SELECT COUNT(*) FROM Registers WHERE Id = @r AND FonRegisteredAt IS NOT NULL",
            ("@r", registerId));
        Assert.Equal(1, stamped);
    }

    // Printers: the receipt printer model and the default rule.

    [Fact]
    public async Task ReceiptPrinter_CannotBeTheDefault()
    {
        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            FiscalTestData.SeedPrinterAsync(_factory, Unique("Bon Standard"), model: 1, isDefault: true));

        AssertCheckViolation(exception);
    }

    [Fact]
    public async Task LabelPrinter_CanBeTheDefault()
    {
        var id = await FiscalTestData.SeedPrinterAsync(_factory, Unique("Etikett Standard"), model: 0, isDefault: true);
        try
        {
            var isDefault = await PosTestData.ScalarAsync<bool>(_factory, "SELECT IsDefault FROM Printers WHERE Id = @id", ("@id", id));
            Assert.True(isDefault);
        }
        finally
        {
            // The default index is not per type: another test must not find this default still set.
            await PosTestData.ExecuteAsync(_factory, "UPDATE Printers SET IsDefault = 0 WHERE Id = @id", ("@id", id));
        }
    }

    // PrintJobs (renamed from LabelPrintJobs): the kind and its per-kind checks.

    [Fact]
    public async Task PrintJobs_IsTheRenamedTable()
    {
        var renamed = await PosTestData.ScalarAsync<int>(
            _factory,
            "SELECT CASE WHEN OBJECT_ID('PrintJobs', 'U') IS NOT NULL AND OBJECT_ID('LabelPrintJobs', 'U') IS NULL THEN 1 ELSE 0 END");
        Assert.Equal(1, renamed);
    }

    [Fact]
    public async Task LabelJob_NeedsAtLeastOneArticleAndLabel()
    {
        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            FiscalTestData.InsertPrintJobAsync(_factory, kind: 0, items: "[]", itemsHash: FiscalTestData.ZeroHash(), articleCount: 0, labelCount: 1, document: null, printerId: null));

        AssertCheckViolation(exception);
    }

    [Fact]
    public async Task ReceiptJob_HasNoItemsOrCounts()
    {
        var printerId = await FiscalTestData.SeedReceiptPrinterAsync(_factory, Unique("Bon Job"));

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            FiscalTestData.InsertPrintJobAsync(_factory, kind: 1, items: null, itemsHash: null, articleCount: 1, labelCount: 0, document: new byte[] { 1 }, printerId: printerId));

        AssertCheckViolation(exception);
    }

    [Fact]
    public async Task ReceiptJob_WithADocumentIsAccepted()
    {
        var printerId = await FiscalTestData.SeedReceiptPrinterAsync(_factory, Unique("Bon Dokument"));

        var jobId = await FiscalTestData.InsertPrintJobAsync(_factory, kind: 1, items: null, itemsHash: null, articleCount: 0, labelCount: 0, document: new byte[] { 1, 2, 3 }, printerId: printerId);

        var kind = await PosTestData.ScalarAsync<byte>(_factory, "SELECT Kind FROM PrintJobs WHERE Id = @id", ("@id", jobId));
        Assert.Equal((byte)1, kind);
    }

    [Fact]
    public async Task PrintJobKind_OutsideZeroAndOne_IsRefused()
    {
        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            FiscalTestData.InsertPrintJobAsync(_factory, kind: 2, items: "[]", itemsHash: FiscalTestData.ZeroHash(), articleCount: 1, labelCount: 1, document: null, printerId: null));

        AssertCheckViolation(exception);
    }

    // FiscalReceipts: the identification of a signed receipt, the transaction and the requests.

    [Theory]
    [InlineData(0, null, true)]
    [InlineData(1, null, false)]
    [InlineData(1, "ft1A3#42", true)]
    public async Task FiscalReceipt_SignedNeedsAnIdentification(int status, string? identification, bool accepted)
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, Unique("Beleg Status"));
        var transactionId = await FiscalTestData.InsertTransactionAsync(_factory, register.RegisterId, 1, kind: 5, dayId: null, amount: 0m);

        if (accepted)
        {
            await FiscalTestData.SeedFiscalReceiptAsync(
                _factory, transactionId, register.RegisterId, register.QueueId, register.ProfileVersionId, 1, (byte)status, identification);
            return;
        }

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            FiscalTestData.SeedFiscalReceiptAsync(
                _factory, transactionId, register.RegisterId, register.QueueId, register.ProfileVersionId, 1, (byte)status, identification));

        AssertCheckViolation(exception);
    }

    [Fact]
    public async Task FiscalReceipt_ReferencesAnExistingTransaction()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, Unique("Beleg ohne Vorgang"));

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            FiscalTestData.SeedFiscalReceiptAsync(
                _factory, Guid.NewGuid(), register.RegisterId, register.QueueId, register.ProfileVersionId, 1));

        AssertForeignKeyViolation(exception);
    }

    [Fact]
    public async Task FiscalRequest_OperationIdIsThePrimaryKey()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, Unique("Anfrage"));
        var transactionId = await FiscalTestData.InsertTransactionAsync(_factory, register.RegisterId, 1, kind: 5, dayId: null, amount: 0m);
        await FiscalTestData.SeedFiscalReceiptAsync(_factory, transactionId, register.RegisterId, register.QueueId, register.ProfileVersionId, 1);
        var operationId = Guid.NewGuid();
        await InsertFiscalRequestAsync(operationId, transactionId);

        var exception = await Assert.ThrowsAsync<SqlException>(() => InsertFiscalRequestAsync(operationId, transactionId));

        AssertUnique(exception);
    }

    private Task InsertFiscalRequestAsync(Guid operationId, Guid transactionId) =>
        PosTestData.ExecuteAsync(
            _factory,
            "INSERT INTO FiscalRequests (OperationId, TransactionId, Mode, Body, BodyHash, CreatedAt) " +
            "VALUES (@o, @t, 1, N'{}', @h, SYSDATETIMEOFFSET())",
            ("@o", operationId), ("@t", transactionId), ("@h", FiscalTestData.ZeroHash()));

    // FiscalOutages: one open outage per register and the reporting stamp.

    [Fact]
    public async Task OpenOutage_IsUniquePerRegister()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Ausfall offen"));
        await FiscalTestData.SeedOutageAsync(_factory, registerId, DateTimeOffset.UtcNow, endedAt: null);

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            FiscalTestData.SeedOutageAsync(_factory, registerId, DateTimeOffset.UtcNow, endedAt: null));

        AssertUnique(exception);
    }

    [Fact]
    public async Task EndedOutages_MayRepeatPerRegister()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Ausfall beendet"));
        var start = DateTimeOffset.UtcNow.AddHours(-3);
        await FiscalTestData.SeedOutageAsync(_factory, registerId, start, endedAt: start.AddHours(1));
        await FiscalTestData.SeedOutageAsync(_factory, registerId, start.AddHours(2), endedAt: start.AddHours(2.5));

        await FiscalTestData.SeedOutageAsync(_factory, registerId, start.AddHours(3), endedAt: null);

        var count = await PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(*) FROM FiscalOutages WHERE RegisterId = @r", ("@r", registerId));
        Assert.Equal(3, count);
    }

    [Fact]
    public async Task OutageStamp_OnlyTheDateIsRefused()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Ausfall Stempel"));
        var outageId = await FiscalTestData.SeedOutageAsync(_factory, registerId, DateTimeOffset.UtcNow, endedAt: null);

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.ExecuteAsync(_factory, "UPDATE FiscalOutages SET ReportedAt = SYSDATETIMEOFFSET() WHERE Id = @id", ("@id", outageId)));

        AssertCheckViolation(exception);
    }

    [Fact]
    public async Task OutageStamp_AllThreeColumnsAreAccepted()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Ausfall gemeldet"));
        var outageId = await FiscalTestData.SeedOutageAsync(_factory, registerId, DateTimeOffset.UtcNow, endedAt: null);

        await PosTestData.ExecuteAsync(
            _factory,
            "UPDATE FiscalOutages SET ReportedAt = SYSDATETIMEOFFSET(), ReportedById = @by, ReportedByName = 'Test' WHERE Id = @id",
            ("@id", outageId), ("@by", Guid.NewGuid()));

        var stamped = await PosTestData.ScalarAsync<int>(
            _factory,
            "SELECT COUNT(*) FROM FiscalOutages WHERE Id = @id AND ReportedAt IS NOT NULL AND ReportedById IS NOT NULL AND ReportedByName IS NOT NULL",
            ("@id", outageId));
        Assert.Equal(1, stamped);
    }

    // Single-row tables.

    [Fact]
    public async Task FiscalSettings_IsASingleRow()
    {
        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.ExecuteAsync(_factory, "INSERT INTO FiscalSettings (Id) VALUES (2)"));

        AssertCheckViolation(exception);
    }

    [Fact]
    public async Task CompanyProfile_IsASingleRow()
    {
        var versionId = await FiscalTestData.SeedCompanyProfileVersionAsync(_factory, "Firma Einzeilig");

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            FiscalTestData.SeedCompanyProfileAsync(_factory, 2, versionId));

        AssertCheckViolation(exception);
    }

    [Fact]
    public async Task CompanyProfile_AcceptsTheRowOne()
    {
        var versionId = await FiscalTestData.SeedCompanyProfileVersionAsync(_factory, "Firma Zeile eins");

        await FiscalTestData.SeedCompanyProfileAsync(_factory, 1, versionId);

        var count = await PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(*) FROM CompanyProfile WHERE Id = 1");
        Assert.Equal(1, count);
    }

    // FiscalConnectionStates: the single row of the migration (data-model, research R26) and the status of the export records.

    [Fact]
    public async Task FiscalConnectionState_ExistsOnceAfterTheMigration_AndIsNeverChecked()
    {
        var count = await PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(*) FROM FiscalConnectionStates WHERE Id = 1 AND LastEchoAt IS NULL AND Outcome IS NULL");

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task FiscalConnectionState_RefusesASecondRow()
    {
        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.ExecuteAsync(_factory, "INSERT INTO FiscalConnectionStates (Id) VALUES (2)"));

        AssertCheckViolation(exception);
    }

    [Fact]
    public async Task FiscalConnectionState_RefusesAnUnknownOutcome()
    {
        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.ExecuteAsync(_factory, "UPDATE FiscalConnectionStates SET Outcome = 3"));

        AssertCheckViolation(exception);
    }

    [Fact]
    public async Task TheMiddlewareTablesAreGone()
    {
        var count = await PosTestData.ScalarAsync<int>(
            _factory,
            "SELECT COUNT(*) FROM sys.tables WHERE name IN (N'MiddlewareConnections', N'MiddlewareConnectionStates', N'FiscalProbes')");

        Assert.Equal(0, count);
    }

    // ReceiptPrints: the business record has no foreign key to Printers.

    [Fact]
    public async Task ReceiptPrint_KeepsItsRecordWhenThePrinterIsDeleted()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Druck Protokoll"));
        var transactionId = await FiscalTestData.InsertTransactionAsync(_factory, registerId, 1, kind: 5, dayId: null, amount: 0m);
        var printerId = await FiscalTestData.SeedReceiptPrinterAsync(_factory, Unique("Bon gelöscht"));
        var printId = Guid.NewGuid();
        await PosTestData.ExecuteAsync(
            _factory,
            "INSERT INTO ReceiptPrints (Id, TransactionId, Variant, PrinterId, PrinterName, JobId, Outcome) " +
            "VALUES (@id, @t, 1, @p, N'Bon gelöscht', @j, 1)",
            ("@id", printId), ("@t", transactionId), ("@p", printerId), ("@j", Guid.NewGuid()));

        await PosTestData.ExecuteAsync(_factory, "DELETE FROM Printers WHERE Id = @p", ("@p", printerId));

        var records = await PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(*) FROM ReceiptPrints WHERE Id = @id", ("@id", printId));
        Assert.Equal(1, records);
    }

    // SaleColumns: kinds 5 to 9 carry no sale, cash or card column.

    [Theory]
    [InlineData(5, "CardAmount")]
    [InlineData(6, "CardAmount")]
    [InlineData(9, "CardAmount")]
    [InlineData(5, "CardPaymentId")]
    [InlineData(7, "CardPaymentId")]
    [InlineData(5, "CardRefundId")]
    [InlineData(8, "CardRefundId")]
    public async Task KindsFiveToNine_RefuseCardColumns(int kind, string column)
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Sonder Karte"));
        var paymentId = await InsertCardPaymentAsync(registerId, null, null);
        // Another register: a register has at most one start receipt, one stop receipt.
        var otherRegisterId = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Sonder Karte Original"));
        var originalId = await FiscalTestData.InsertTransactionAsync(_factory, otherRegisterId, 1, kind: 5, dayId: null, amount: 0m);
        var refundId = Guid.NewGuid();
        await PosTestData.ExecuteAsync(
            _factory,
            "INSERT INTO CardRefunds (Id, OriginalTransactionId, CancellationId, CardPaymentId, Amount, Status, RequestedAt, RequestedById, RequestedByName) " +
            "VALUES (@id, @o, @c, @p, 5, 1, SYSDATETIMEOFFSET(), @by, N'Test')",
            ("@id", refundId), ("@o", originalId), ("@c", Guid.NewGuid()), ("@p", paymentId), ("@by", Guid.NewGuid()));
        object value = column switch
        {
            "CardAmount" => 1.00m,
            "CardPaymentId" => paymentId,
            _ => refundId,
        };

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.ExecuteAsync(
                _factory,
                "INSERT INTO RegisterTransactions (Id, RegisterId, Number, Kind, DayId, RecordedAt, RecordedById, RecordedByName, Amount, BalanceAfter, " +
                column + ") VALUES (@id, @r, 1, @k, NULL, SYSDATETIMEOFFSET(), @by, 'Test', 0, 0, @v)",
                ("@id", Guid.NewGuid()), ("@r", registerId), ("@k", (byte)kind), ("@by", Guid.NewGuid()), ("@v", value)));

        AssertCheckViolation(exception);
        if (column != "CardAmount")
        {
            // CardAmount is also refused by CK_RegisterTransactions_CardAmountKind; the ids only by the third branch of SaleColumns.
            Assert.Contains("CK_RegisterTransactions_SaleColumns", exception.Message);
        }
    }

    // CardPayments: card type and last four digits (feature 012 on 013).

    private async Task<Guid> InsertCardPaymentAsync(Guid registerId, string? cardType, string? cardLast4)
    {
        var id = Guid.NewGuid();
        await PosTestData.ExecuteAsync(
            _factory,
            "INSERT INTO CardPayments (Id, RegisterId, TerminalName, SaleId, SaleRequest, Total, CashPart, Amount, Status, StartedAt, Deadline, " +
            "StartedById, StartedByName, CardType, CardLast4) VALUES (@id, @r, N'T', @s, N'{}', 5, 0, 5, 5, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET(), " +
            "@by, N'Test', @type, @last4)",
            ("@id", id), ("@r", registerId), ("@s", Guid.NewGuid()), ("@by", Guid.NewGuid()),
            ("@type", (object?)cardType ?? DBNull.Value), ("@last4", (object?)cardLast4 ?? DBNull.Value));
        return id;
    }

    [Fact]
    public async Task CardPayment_CardColumnsAreNullableAndTyped()
    {
        var types = await PosTestData.ScalarAsync<string>(
            _factory,
            "SELECT STRING_AGG(COLUMN_NAME + ':' + DATA_TYPE + ':' + ISNULL(CAST(CHARACTER_MAXIMUM_LENGTH AS varchar(10)), '') + ':' + IS_NULLABLE, ',') " +
            "WITHIN GROUP (ORDER BY COLUMN_NAME) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'CardPayments' AND COLUMN_NAME IN ('CardType', 'CardLast4')");

        Assert.Equal("CardLast4:char:4:YES,CardType:varchar:20:YES", types);
    }

    [Fact]
    public async Task CardPayment_AcceptsNoCardData()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Karte leer"));

        await InsertCardPaymentAsync(registerId, null, null);
    }

    [Fact]
    public async Task CardPayment_AcceptsFourDigits()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Karte 4"));

        await InsertCardPaymentAsync(registerId, "VISA", "0042");
    }

    [Theory]
    [InlineData("12a4")]
    [InlineData("12 4")]
    [InlineData("12-4")]
    public async Task CardPayment_RefusesLast4WithNonDigits(string last4)
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, Unique("Karte x"));

        var exception = await Assert.ThrowsAsync<SqlException>(() => InsertCardPaymentAsync(registerId, "VISA", last4));

        AssertCheckViolation(exception);
    }

    // ReceiptPrints: queued prints, automatic prints and prints without a job.

    private async Task<(Guid TransactionId, Guid PrinterId)> SeedPrintPrerequisitesAsync(string name)
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, Unique(name));
        var transactionId = await FiscalTestData.InsertTransactionAsync(_factory, registerId, 1, kind: 5, dayId: null, amount: 0m);
        return (transactionId, Guid.NewGuid());
    }

    private Task InsertReceiptPrintAsync(Guid transactionId, Guid printerId, int outcome, Guid? jobId, string? reason = null) =>
        PosTestData.ExecuteAsync(
            _factory,
            "INSERT INTO ReceiptPrints (Id, TransactionId, Variant, PrinterId, PrinterName, JobId, Outcome, Reason) " +
            "VALUES (@id, @t, 1, @p, N'Bon', @j, @o, @reason)",
            ("@id", Guid.NewGuid()), ("@t", transactionId), ("@p", printerId), ("@j", (object?)jobId ?? DBNull.Value), ("@o", (byte)outcome),
            ("@reason", (object?)reason ?? DBNull.Value));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task ReceiptPrint_AcceptsOutcomesZeroToFour(int outcome)
    {
        var (transactionId, printerId) = await SeedPrintPrerequisitesAsync("Bon Ergebnis");

        await InsertReceiptPrintAsync(transactionId, printerId, outcome, Guid.NewGuid());
    }

    [Fact]
    public async Task ReceiptPrint_RefusesOutcomeFive()
    {
        var (transactionId, printerId) = await SeedPrintPrerequisitesAsync("Bon Ergebnis fuenf");

        var exception = await Assert.ThrowsAsync<SqlException>(() => InsertReceiptPrintAsync(transactionId, printerId, 5, Guid.NewGuid()));

        AssertCheckViolation(exception);
    }

    [Fact]
    public async Task ReceiptPrint_JobIdMayBeNull_AndReasonMayBeExpired()
    {
        var (transactionId, printerId) = await SeedPrintPrerequisitesAsync("Bon ohne Auftrag");

        await InsertReceiptPrintAsync(transactionId, printerId, 4, null);
        await InsertReceiptPrintAsync(transactionId, printerId, 2, null, "expired");
    }

    [Fact]
    public async Task ReceiptPrint_AutomaticDefaultsToFalse()
    {
        var (transactionId, printerId) = await SeedPrintPrerequisitesAsync("Bon automatisch");
        await InsertReceiptPrintAsync(transactionId, printerId, 1, Guid.NewGuid());

        var automatic = await PosTestData.ScalarAsync<bool>(
            _factory,
            "SELECT Automatic FROM ReceiptPrints WHERE TransactionId = @t",
            ("@t", transactionId));
        var nullable = await PosTestData.ScalarAsync<string>(
            _factory,
            "SELECT IS_NULLABLE FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'ReceiptPrints' AND COLUMN_NAME = 'Automatic'");

        Assert.False(automatic);
        Assert.Equal("NO", nullable);
    }

    [Fact]
    public async Task ReceiptPrint_HasAFilteredIndexOnQueuedPrints()
    {
        var definition = await PosTestData.ScalarAsync<string>(
            _factory,
            "SELECT i.filter_definition + '|' + c.name FROM sys.indexes i " +
            "JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0 " +
            "JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id " +
            "WHERE i.object_id = OBJECT_ID('ReceiptPrints') AND i.has_filter = 1");

        Assert.Equal("([Outcome]=(4))|RequestedAt", definition);
    }

    // RegisterDayClosings: the counted denominations (research R25).

    [Fact]
    public async Task DayClosing_DenominationsIsNullableNvarchar1000()
    {
        var column = await PosTestData.ScalarAsync<string>(
            _factory,
            "SELECT DATA_TYPE + ':' + CAST(CHARACTER_MAXIMUM_LENGTH AS varchar(10)) + ':' + IS_NULLABLE FROM INFORMATION_SCHEMA.COLUMNS " +
            "WHERE TABLE_NAME = 'RegisterDayClosings' AND COLUMN_NAME = 'Denominations'");

        Assert.Equal("nvarchar:1000:YES", column);
    }
}
