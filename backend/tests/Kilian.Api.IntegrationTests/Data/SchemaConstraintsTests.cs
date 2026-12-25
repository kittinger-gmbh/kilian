using Kilian.Api.Data;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.MovementReasons;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Data;

/// <summary>The database itself enforces the master data rules (data-model.md), whatever the API does.</summary>
public sealed class SchemaConstraintsTests : IClassFixture<KilianFactory>
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;
    private const int CheckViolation = 547;
    private const int ForeignKeyViolation = 547;
    private const int ArithmeticOverflow = 8115;
    private const int StringTruncation = 2628;

    private static int _articleParents;

    private readonly KilianFactory _factory;

    public SchemaConstraintsTests(KilianFactory factory)
    {
        _factory = factory;
        // The factory creates the database; starting the host applies the migrations.
        _ = factory.CreateClient();
    }

    private SqlConnection Open()
    {
        var connection = new SqlConnection(_factory.ConnectionString);
        connection.Open();
        return connection;
    }

    private void Run(string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        command.ExecuteNonQuery();
    }

    private static SqlException Fails(Action action) => Assert.Throws<SqlException>(action);

    private static void AssertUnique(SqlException exception) =>
        Assert.True(exception.Number is UniqueIndexViolation or UniqueConstraintViolation, $"Expected a unique violation, got {exception.Number}: {exception.Message}");

    private Guid InsertTaxRate(string percentage)
    {
        var id = Guid.NewGuid();
        Run($"INSERT INTO TaxRates (Id, Percentage, IsActive) VALUES (@id, {percentage}, 1)", ("@id", id));
        return id;
    }

    private Guid InsertAccount(int number, string name, Guid taxRateId)
    {
        var id = Guid.NewGuid();
        Run(
            "INSERT INTO ProceedsAccounts (Id, AccountNumber, Name, TaxRateId, IsActive) VALUES (@id, @n, @name, @t, 1)",
            ("@id", id), ("@n", number), ("@name", name), ("@t", taxRateId));
        return id;
    }

    private Guid InsertCategory(string name, Guid accountId, Guid? parentId)
    {
        var id = Guid.NewGuid();
        Run(
            "INSERT INTO Categories (Id, Name, ParentId, ProceedsAccountId, IsActive) VALUES (@id, @name, @p, @a, 1)",
            ("@id", id), ("@name", name), ("@p", (object?)parentId ?? DBNull.Value), ("@a", accountId));
        return id;
    }

    private const string CommissionCategoryId = "00000000-0000-7000-8000-000000000101";

    private void InsertAccountWithoutTaxRate(int number, string name) => Run(
        "INSERT INTO ProceedsAccounts (Id, AccountNumber, Name, TaxRateId, IsActive) VALUES (@id, @n, @name, NULL, 1)",
        ("@id", Guid.NewGuid()), ("@n", number), ("@name", name));

    [Fact]
    public void MigrationSeedsTheBuiltInCommissionCategory_WithoutAccount()
    {
        Assert.Equal(
            1,
            Scalar<int>(
                "SELECT COUNT(*) FROM Categories WHERE Id = @id AND Name = N'Kommissionsware' AND ParentId IS NULL AND ProceedsAccountId IS NULL AND IsActive = 1 AND NoCustomerDiscount = 0",
                ("@id", Guid.Parse(CommissionCategoryId))));
    }

    [Fact]
    public void MigrationSeedsTheCreatedHistoryOfTheCommissionCategory()
    {
        var changes = Scalar<string>(
            "SELECT MAX(Changes) FROM HistoryEntries WHERE EntityType = 3 AND EntityId = @id AND Event = 0 AND ActorId = 'system' AND ActorName = 'System' HAVING COUNT(*) = 1",
            ("@id", Guid.Parse(CommissionCategoryId)));

        Assert.Equal(
            """[{"field":"name","old":null,"new":"Kommissionsware"},{"field":"noCustomerDiscount","old":null,"new":false},{"field":"isActive","old":null,"new":true}]""",
            changes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(CommissionCategoryId)]
    public void CategoryAccount_IsRequired_ForEveryOtherCategory(string? parentId)
    {
        var exception = Fails(() => Run(
            "INSERT INTO Categories (Id, Name, ParentId, ProceedsAccountId, IsActive) VALUES (@id, @name, @p, NULL, 1)",
            ("@id", Guid.NewGuid()), ("@name", "Ohne Konto " + Guid.NewGuid().ToString("N")), ("@p", parentId is null ? DBNull.Value : Guid.Parse(parentId))));

        Assert.Equal(CheckViolation, exception.Number);
        Assert.Contains("CK_Categories_Account", exception.Message);
    }

    [Fact]
    public void CommissionCategory_CannotHaveAnAccount()
    {
        var account = InsertAccount(4711, "Konto für Kommissionsware", InsertTaxRate("41.5"));

        var exception = Fails(() => Run(
            "UPDATE Categories SET ProceedsAccountId = @a WHERE Id = @id", ("@a", account), ("@id", Guid.Parse(CommissionCategoryId))));

        Assert.Equal(CheckViolation, exception.Number);
        Assert.Contains("CK_Categories_Account", exception.Message);
    }

    [Theory]
    [InlineData(3000)]
    [InlineData(3999)]
    public void ClearingAccountNumber_WithoutTaxRate_IsAccepted(int number)
    {
        InsertAccountWithoutTaxRate(number, "Verrechnung " + number);

        // Removed again: the numbers are unique, and the tests that migrate this database down cannot keep a Verrechnungskonto.
        Run("DELETE FROM ProceedsAccounts WHERE AccountNumber = @n", ("@n", number));
    }

    [Theory]
    [InlineData(3000, "42.5")]
    [InlineData(3500, "43.5")]
    public void ClearingAccountNumber_WithTaxRate_IsRefused(int number, string percentage)
    {
        var rate = InsertTaxRate(percentage);

        var exception = Fails(() => InsertAccount(number, "Verrechnung mit Steuersatz " + number, rate));

        Assert.Equal(CheckViolation, exception.Number);
        Assert.Contains("CK_ProceedsAccounts_AccountNumber", exception.Message);
    }

    /// <summary>Inserts one sale line with the foreign keys switched off, so that only the CHECK constraints decide; rolled back.</summary>
    private void InsertSaleLine(object taxRate, object taxRateId) => Run(
        """
        SET XACT_ABORT ON;
        BEGIN TRANSACTION;
        DECLARE @off nvarchar(max) = (SELECT STRING_AGG(CAST('ALTER TABLE RegisterSaleLines NOCHECK CONSTRAINT ' + QUOTENAME(name) AS nvarchar(max)), ';') FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID('RegisterSaleLines'));
        EXEC (@off);
        INSERT INTO RegisterSaleLines (TransactionId, Position, ArticleId, ArticleName, [Count], UnitPrice, LineDiscount, DistributedDiscount, LineTotal, TaxRate, TaxRateId, AccountId)
        VALUES (NEWID(), 0, NEWID(), N'Zeile', 1, 1, 0, 0, 1, @rate, @rateId, NEWID());
        ROLLBACK TRANSACTION;
        """,
        ("@rate", taxRate), ("@rateId", taxRateId));

    [Fact]
    public void SaleLine_WithoutBothTaxRateColumns_IsAccepted() => InsertSaleLine(DBNull.Value, DBNull.Value);

    [Fact]
    public void SaleLine_WithBothTaxRateColumns_IsAccepted() => InsertSaleLine(20m, Guid.NewGuid());

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SaleLine_WithOnlyOneTaxRateColumn_IsRefused(bool rateSet)
    {
        var exception = Fails(() => InsertSaleLine(rateSet ? 20m : DBNull.Value, rateSet ? DBNull.Value : Guid.NewGuid()));

        Assert.Equal(CheckViolation, exception.Number);
        Assert.Contains("CK_RegisterSaleLines_TaxRate", exception.Message);
    }

    [Fact]
    public void TaxRatePercentage_IsUnique_20And20_00Collide()
    {
        InsertTaxRate("20");

        AssertUnique(Fails(() => InsertTaxRate("20.00")));
    }

    [Theory]
    [InlineData("-0.01")]
    [InlineData("100.01")]
    public void TaxRatePercentage_OutsideZeroToHundred_IsRefused(string value)
    {
        var exception = Fails(() => InsertTaxRate(value));

        Assert.Equal(CheckViolation, exception.Number);
    }

    [Theory]
    [InlineData("supported", true)]
    [InlineData("unsupported", true)]
    [InlineData("unknown", true)]
    [InlineData("maybe", false)]
    [InlineData("", false)]
    public void CardTerminalMenuLockSupport_AllowsOnlyTheThreeStates(string value, bool accepted)
    {
        var id = Guid.NewGuid();
        void Insert() => Run(
            "INSERT INTO CardTerminals (Id, Name, ReaderId, DeviceModel, MenuLockActive, MenuLockSupport, IsActive) VALUES (@id, @name, @reader, 'solo', 0, @s, 1)",
            ("@id", id), ("@name", "Support " + id.ToString("N")), ("@reader", "rdr_" + id.ToString("N")[..20]), ("@s", value));

        if (accepted)
        {
            Insert();
        }
        else
        {
            Assert.Equal(CheckViolation, Fails(Insert).Number);
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("100")]
    public void TaxRatePercentage_ZeroAndHundred_AreAccepted(string value) => InsertTaxRate(value);

    [Theory]
    [InlineData(3999)]
    [InlineData(5000)]
    public void AccountNumber_OutsideRange_IsRefused(int number)
    {
        var rate = InsertTaxRate((13 + (number % 10)).ToString() + ".5");

        var exception = Fails(() => InsertAccount(number, "Außerhalb " + number, rate));

        Assert.Equal(CheckViolation, exception.Number);
    }

    [Fact]
    public void AccountNumber_BoundariesAreAccepted_AndUnique()
    {
        var rate = InsertTaxRate("10.5");
        InsertAccount(4000, "Untergrenze", rate);
        InsertAccount(4999, "Obergrenze", rate);

        AssertUnique(Fails(() => InsertAccount(4000, "Anderer Name", rate)));
    }

    [Fact]
    public void AccountName_IsUniqueIgnoringCapitalisation()
    {
        var rate = InsertTaxRate("7.7");
        InsertAccount(4100, "Erlöse 20 %", rate);

        AssertUnique(Fails(() => InsertAccount(4101, "erlöse 20 %", rate)));
    }

    [Fact]
    public void CategoryNames_AreUniquePerParent_IncludingTopLevel()
    {
        var rate = InsertTaxRate("5.5");
        var account = InsertAccount(4200, "Kategorien", rate);

        InsertCategory("Wohnen", account, null);
        AssertUnique(Fails(() => InsertCategory("wohnen", account, null)));

        var parentA = InsertCategory("Garten", account, null);
        var parentB = InsertCategory("Küche", account, null);
        InsertCategory("Zubehör", account, parentA);
        InsertCategory("Zubehör", account, parentB);
        AssertUnique(Fails(() => InsertCategory("Zubehör", account, parentA)));
    }

    [Fact]
    public void ForeignKeys_AreNoAction_DeletingAReferencedRowFails()
    {
        var rate = InsertTaxRate("1.5");
        var account = InsertAccount(4300, "Referenziert", rate);
        var parent = InsertCategory("Eltern", account, null);
        InsertCategory("Kind", account, parent);

        Assert.Equal(ForeignKeyViolation, Fails(() => Run("DELETE FROM TaxRates WHERE Id = @id", ("@id", rate))).Number);
        Assert.Equal(ForeignKeyViolation, Fails(() => Run("DELETE FROM ProceedsAccounts WHERE Id = @id", ("@id", account))).Number);
        Assert.Equal(ForeignKeyViolation, Fails(() => Run("DELETE FROM Categories WHERE Id = @id", ("@id", parent))).Number);
    }

    [Fact]
    public void HistoryEntries_Exists_AndVendorHistoryEntries_DoesNot()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT (SELECT COUNT(*) FROM sys.tables WHERE name = 'HistoryEntries'), (SELECT COUNT(*) FROM sys.tables WHERE name = 'VendorHistoryEntries')";
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());

        Assert.Equal(1, reader.GetInt32(0));
        Assert.Equal(0, reader.GetInt32(1));
    }

    private Guid InsertVendor(string name)
    {
        var id = Guid.NewGuid();
        Run("INSERT INTO Vendors (Id, Name, CalculationFactor, IsActive) VALUES (@id, @name, 2.00, 1)", ("@id", id), ("@name", name));
        return id;
    }

    private (Guid Vendor, Guid Category) InsertArticleParents()
    {
        var vendor = InsertVendor("Lieferant " + Guid.NewGuid());
        // Tax rates and account numbers are unique; the counter is static because every test shares one database.
        var n = Interlocked.Increment(ref _articleParents);
        var rate = InsertTaxRate((30 + n * 0.01m).ToString(System.Globalization.CultureInfo.InvariantCulture));
        var account = InsertAccount(4100 + n, "Konto " + Guid.NewGuid(), rate);
        var category = InsertCategory("Kategorie " + Guid.NewGuid(), account, null);
        return (vendor, category);
    }

    private Guid InsertArticle(Guid vendor, Guid category, string buying = "1.00", string selling = "2.00", string name = "Artikel")
    {
        var id = Guid.NewGuid();
        Run(
            $"INSERT INTO Articles (Id, Name, VendorId, CategoryId, BuyingPrice, SellingPrice, IsActive) VALUES (@id, @name, @v, @c, {buying}, {selling}, 1)",
            ("@id", id), ("@name", name), ("@v", vendor), ("@c", category));
        return id;
    }

    private void InsertEan(Guid article, string ean) =>
        Run("INSERT INTO ArticleEans (Ean, ArticleId) VALUES (@e, @a)", ("@e", ean), ("@a", article));

    private T Scalar<T>(string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return (T)command.ExecuteScalar()!;
    }

    [Fact]
    public void ArticleNumber_IsAssignedByTheDatabase_AscendingAndUnique()
    {
        var (vendor, category) = InsertArticleParents();
        var first = InsertArticle(vendor, category);
        var second = InsertArticle(vendor, category);

        var a = Scalar<int>("SELECT ArticleNumber FROM Articles WHERE Id = @id", ("@id", first));
        var b = Scalar<int>("SELECT ArticleNumber FROM Articles WHERE Id = @id", ("@id", second));
        Assert.True(b > a);
        var index = Scalar<int>(
            "SELECT COUNT(*) FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id " +
            "WHERE i.object_id = OBJECT_ID('Articles') AND i.is_unique = 1 AND i.is_primary_key = 0 AND c.name = 'ArticleNumber'");
        Assert.Equal(1, index);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-0.01")]
    [InlineData("100000.00")]
    public void ArticlePrices_OutsideRange_AreRefused(string value)
    {
        var (vendor, category) = InsertArticleParents();

        // 100000.00 does not even fit decimal(7,2); everything else is refused by the CHECK constraint.
        Assert.Contains(Fails(() => InsertArticle(vendor, category, buying: value)).Number, new[] { CheckViolation, ArithmeticOverflow });
        Assert.Contains(Fails(() => InsertArticle(vendor, category, selling: value)).Number, new[] { CheckViolation, ArithmeticOverflow });
    }

    [Fact]
    public void ArticlePrices_Boundaries_AreAccepted()
    {
        var (vendor, category) = InsertArticleParents();

        InsertArticle(vendor, category, buying: "0.01", selling: "99999.99");
        InsertArticle(vendor, category, buying: "99999.99", selling: "0.01");
    }

    [Fact]
    public void ArticleName_IsNvarchar200()
    {
        var (vendor, category) = InsertArticleParents();
        InsertArticle(vendor, category, name: new string('ä', 200));

        var length = Scalar<short>("SELECT max_length FROM sys.columns WHERE object_id = OBJECT_ID('Articles') AND name = 'Name'");
        var type = Scalar<string>("SELECT t.name FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id WHERE c.object_id = OBJECT_ID('Articles') AND c.name = 'Name'");
        Assert.Equal("nvarchar", type);
        Assert.Equal(400, length);
        Assert.Throws<SqlException>(() => InsertArticle(vendor, category, name: new string('x', 201)));
    }

    [Fact]
    public void ArticleForeignKeys_AreNoAction_DeletingAReferencedVendorOrCategoryFails()
    {
        var (vendor, category) = InsertArticleParents();
        InsertArticle(vendor, category);

        Assert.Equal(ForeignKeyViolation, Fails(() => Run("DELETE FROM Vendors WHERE Id = @id", ("@id", vendor))).Number);
        Assert.Equal(ForeignKeyViolation, Fails(() => Run("DELETE FROM Categories WHERE Id = @id", ("@id", category))).Number);
    }

    [Fact]
    public void Ean_IsThePrimaryKey_TheSameEanOnTwoArticlesFails()
    {
        var (vendor, category) = InsertArticleParents();
        var one = InsertArticle(vendor, category);
        var two = InsertArticle(vendor, category);
        InsertEan(one, "5000000000017");

        Assert.Equal(UniqueConstraintViolation, Fails(() => InsertEan(two, "5000000000017")).Number);
    }

    [Theory]
    [InlineData("1234567")]
    [InlineData("40063813339310")]
    [InlineData("40063813339A1")]
    public void Ean_NotEightOrThirteenDigits_IsRefused(string ean)
    {
        var (vendor, category) = InsertArticleParents();
        var article = InsertArticle(vendor, category);

        // 14 digits do not fit varchar(13); everything else is refused by the CHECK constraint.
        Assert.Contains(Fails(() => InsertEan(article, ean)).Number, new[] { CheckViolation, StringTruncation });
    }

    [Theory]
    [InlineData("12345678", false)]
    [InlineData("5000000000031", false)]
    [InlineData("2100000000010", true)]
    [InlineData("2100001000010", false)]
    [InlineData("2000000000012", false)]
    public void IsCustom_IsComputed_OnlyFor13DigitsStartingWith2100000(string ean, bool expected)
    {
        var (vendor, category) = InsertArticleParents();
        var article = InsertArticle(vendor, category);
        InsertEan(article, ean);

        Assert.Equal(expected, Scalar<bool>("SELECT IsCustom FROM ArticleEans WHERE Ean = @e", ("@e", ean)));
        Assert.True(Scalar<bool>("SELECT is_persisted FROM sys.computed_columns WHERE object_id = OBJECT_ID('ArticleEans') AND name = 'IsCustom'"));
    }

    [Fact]
    public void CustomEan_AtMostOnePerArticle_ButOneOnEachOfTwoArticles()
    {
        var (vendor, category) = InsertArticleParents();
        var one = InsertArticle(vendor, category);
        var two = InsertArticle(vendor, category);
        InsertEan(one, "2100000000027");
        InsertEan(two, "2100000000034");

        AssertUnique(Fails(() => InsertEan(one, "2100000000041")));
        InsertEan(one, "5000000000024");
    }

    [Fact]
    public void DeletingAnArticle_DeletesItsEans()
    {
        var (vendor, category) = InsertArticleParents();
        var article = InsertArticle(vendor, category);
        InsertEan(article, "12345670");

        Run("DELETE FROM Articles WHERE Id = @id", ("@id", article));

        Assert.Equal(0, Scalar<int>("SELECT COUNT(*) FROM ArticleEans WHERE ArticleId = @id", ("@id", article)));
    }

    [Fact]
    public void CustomEanNumbers_StartsAtZero_Max99999_DoesNotCycle()
    {
        Assert.Equal(0, Scalar<int>("SELECT CONVERT(int, start_value) FROM sys.sequences WHERE name = 'CustomEanNumbers'"));
        Assert.Equal(0, Scalar<int>("SELECT CONVERT(int, minimum_value) FROM sys.sequences WHERE name = 'CustomEanNumbers'"));
        Assert.Equal(99999, Scalar<int>("SELECT CONVERT(int, maximum_value) FROM sys.sequences WHERE name = 'CustomEanNumbers'"));
        Assert.Equal(1, Scalar<int>("SELECT CONVERT(int, increment) FROM sys.sequences WHERE name = 'CustomEanNumbers'"));
        Assert.False(Scalar<bool>("SELECT is_cycling FROM sys.sequences WHERE name = 'CustomEanNumbers'"));
        Assert.False(Scalar<bool>("SELECT is_cached FROM sys.sequences WHERE name = 'CustomEanNumbers'"));
    }

    // ---- Stockkeeping (feature 005, data-model.md) ----

    private const int ForeignKeyViolationOnDelete = 547;

    private Guid InsertLocation(string name)
    {
        var id = Guid.NewGuid();
        Run("INSERT INTO StockLocations (Id, Name, IsActive) VALUES (@id, @name, 1)", ("@id", id), ("@name", name));
        return id;
    }

    private Guid InsertReason(string name, byte? fixedKind = null)
    {
        var id = Guid.NewGuid();
        Run(
            "INSERT INTO MovementReasons (Id, Name, IsActive, FixedKind) VALUES (@id, @name, 1, @k)",
            ("@id", id), ("@name", name), ("@k", (object?)fixedKind ?? DBNull.Value));
        return id;
    }

    private Guid InsertMovement(
        byte type,
        byte status,
        Guid? reason = null,
        Guid? vendor = null,
        Guid? source = null,
        Guid? destination = null,
        Guid? reverts = null,
        DateTimeOffset? finalizedAt = null,
        bool setEffectiveAt = true)
    {
        // The effective time is the finalization time, as the app writes it; setEffectiveAt: false writes rows as before the column existed
        // (feature 005) or leaves it NULL like the import before its fix.
        var id = Guid.NewGuid();
        var effective = setEffectiveAt ? ", EffectiveAt" : "";
        var effectiveValue = setEffectiveAt ? ", @finalizedAt" : "";
        Run(
            $"""
            INSERT INTO StockMovements (Id, Type, Status, ReasonId, VendorId, SourceLocationId, DestinationLocationId, RevertsMovementId,
                CreatedAt, CreatedById, CreatedByName, LastChangedAt, LastChangedById, LastChangedByName, FinalizedAt, FinalizedByName{effective})
            VALUES (@id, @type, @status, @reason, @vendor, @source, @destination, @reverts,
                SYSDATETIMEOFFSET(), 'user-1', 'Erika Test', SYSDATETIMEOFFSET(), 'user-1', 'Erika Test', @finalizedAt, @finalizedBy{effectiveValue})
            """,
            ("@id", id), ("@type", type), ("@status", status),
            ("@reason", (object?)reason ?? DBNull.Value),
            ("@vendor", (object?)vendor ?? DBNull.Value),
            ("@source", (object?)source ?? DBNull.Value),
            ("@destination", (object?)destination ?? DBNull.Value),
            ("@reverts", (object?)reverts ?? DBNull.Value),
            ("@finalizedAt", (object?)finalizedAt ?? DBNull.Value),
            ("@finalizedBy", finalizedAt is null ? DBNull.Value : "Erika Test"));
        return id;
    }

    private Guid InsertLine(Guid movement, short position, Guid article, Guid? location = null, decimal? quantity = null)
    {
        var id = Guid.NewGuid();
        Run(
            """
            INSERT INTO StockMovementLines (Id, MovementId, Position, ArticleId, ArticleName, LocationId, Quantity)
            VALUES (@id, @movement, @position, @article, 'Artikel', @location, @quantity)
            """,
            ("@id", id), ("@movement", movement), ("@position", position), ("@article", article),
            ("@location", (object?)location ?? DBNull.Value),
            ("@quantity", (object?)quantity ?? DBNull.Value));
        return id;
    }

    private void InsertEntry(Guid movement, Guid article, Guid location, string delta) =>
        Run(
            $"INSERT INTO StockEntries (MovementId, ArticleId, LocationId, Delta) VALUES (@m, @a, @l, {delta})",
            ("@m", movement), ("@a", article), ("@l", location));

    [Fact]
    public void StockLocationName_IsUniqueIgnoringCapitalisation()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        InsertLocation("Laden " + suffix);

        AssertUnique(Fails(() => InsertLocation("laden " + suffix)));
    }

    [Fact]
    public void StockLocationName_IsNvarchar100()
    {
        var type = Scalar<string>("SELECT t.name FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id WHERE c.object_id = OBJECT_ID('StockLocations') AND c.name = 'Name'");
        var length = Scalar<short>("SELECT max_length FROM sys.columns WHERE object_id = OBJECT_ID('StockLocations') AND name = 'Name'");
        Assert.Equal("nvarchar", type);
        Assert.Equal(200, length);
        Assert.Throws<SqlException>(() => InsertLocation(new string('x', 101)));
    }

    [Fact]
    public void MovementReasonName_IsUniqueIgnoringCapitalisation()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        InsertReason("Bruch " + suffix);

        AssertUnique(Fails(() => InsertReason("bruch " + suffix)));
    }

    [Fact]
    public void MovementReasonFixedKind_IsUniqueWhereNotNull_AdminReasonsMayHaveNull()
    {
        // The migration seeded fixed kind 1 ("Einkauf"); a second one is refused, several NULLs are fine.
        AssertUnique(Fails(() => InsertReason("Zweiter Einkauf " + Guid.NewGuid().ToString("N")[..8], fixedKind: 1)));
        InsertReason("Admin A " + Guid.NewGuid().ToString("N")[..8]);
        InsertReason("Admin B " + Guid.NewGuid().ToString("N")[..8]);
    }

    [Fact]
    public void MigrationSeedsTheFiveFixedReasons_ActiveWithCreatedHistory()
    {
        var expected = new (byte Kind, string Name)[] { (1, "Einkauf"), (2, "Verkauf"), (3, "Umlagerung"), (4, "Storno"), (5, "Inventur") };
        foreach (var (kind, name) in expected)
        {
            Assert.Equal(1, Scalar<int>(
                "SELECT COUNT(*) FROM MovementReasons WHERE FixedKind = @k AND Name = @name AND IsActive = 1",
                ("@k", kind), ("@name", name)));
            Assert.Equal(1, Scalar<int>(
                """
                SELECT COUNT(*) FROM HistoryEntries h JOIN MovementReasons r ON r.Id = h.EntityId
                WHERE h.EntityType = 6 AND h.Event = 0 AND h.ActorId = 'system' AND h.ActorName = 'System' AND r.FixedKind = @k
                """,
                ("@k", kind)));
        }

        Assert.Equal(5, Scalar<int>("SELECT COUNT(*) FROM MovementReasons WHERE FixedKind IS NOT NULL"));
    }

    [Fact]
    public void StockMovementNumber_IsDropped()
    {
        Assert.Equal(0, Scalar<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('StockMovements') AND name = 'Number'"));
    }

    [Fact]
    public void StockMovementType_Delivery_RefusesSourceAndDestination()
    {
        var location = InsertLocation("Typ Delivery " + Guid.NewGuid().ToString("N")[..8]);

        Assert.Equal(CheckViolation, Fails(() => InsertMovement(type: 1, status: 1, source: location)).Number);
        Assert.Equal(CheckViolation, Fails(() => InsertMovement(type: 1, status: 1, destination: location)).Number);
    }

    [Fact]
    public void StockMovementType_Transfer_RefusesVendor()
    {
        var (vendor, _) = InsertArticleParents();

        Assert.Equal(CheckViolation, Fails(() => InsertMovement(type: 2, status: 1, vendor: vendor)).Number);
    }

    [Fact]
    public void StockMovementType_Correction_RefusesVendorSourceAndDestination()
    {
        var (vendor, _) = InsertArticleParents();
        var location = InsertLocation("Typ Correction " + Guid.NewGuid().ToString("N")[..8]);

        Assert.Equal(CheckViolation, Fails(() => InsertMovement(type: 3, status: 1, vendor: vendor)).Number);
        Assert.Equal(CheckViolation, Fails(() => InsertMovement(type: 3, status: 1, source: location)).Number);
        Assert.Equal(CheckViolation, Fails(() => InsertMovement(type: 3, status: 1, destination: location)).Number);
    }

    [Fact]
    public void StockMovementStatus_Finalized_RequiresFinalizedAt()
    {
        Assert.Equal(CheckViolation, Fails(() => InsertMovement(type: 1, status: 2, finalizedAt: null)).Number);
        InsertMovement(type: 1, status: 2, finalizedAt: DateTimeOffset.UtcNow);
    }

    [Fact]
    public void StockMovementStatus_Finalized_RequiresEffectiveAt()
    {
        Assert.Equal(CheckViolation, Fails(() => InsertMovement(type: 1, status: 2, finalizedAt: DateTimeOffset.UtcNow, setEffectiveAt: false)).Number);
        InsertMovement(type: 1, status: 1, setEffectiveAt: false);
    }

    [Fact]
    public void StockMovementRevertsMovementId_IsUniqueWhereNotNull()
    {
        var original = InsertMovement(type: 1, status: 2, finalizedAt: DateTimeOffset.UtcNow);
        InsertMovement(type: 3, status: 1, reverts: original);

        AssertUnique(Fails(() => InsertMovement(type: 3, status: 1, reverts: original)));
    }

    [Fact]
    public void StockMovementLines_UniqueArticleAndLocation_NullLocationCountsAsAValue()
    {
        var (vendor, category) = InsertArticleParents();
        var article = InsertArticle(vendor, category);
        var movement = InsertMovement(type: 1, status: 1);
        InsertLine(movement, 0, article);

        AssertUnique(Fails(() => InsertLine(movement, 1, article)));
    }

    [Fact]
    public void StockMovementLines_DeletingAnArticleSetsTheLineArticleToNull()
    {
        var (vendor, category) = InsertArticleParents();
        var article = InsertArticle(vendor, category);
        var movement = InsertMovement(type: 1, status: 1);
        var line = InsertLine(movement, 0, article);

        Run("DELETE FROM Articles WHERE Id = @id", ("@id", article));

        Assert.Equal(0, Scalar<int>("SELECT COUNT(*) FROM StockMovementLines WHERE Id = @id AND ArticleId IS NOT NULL", ("@id", line)));
        Assert.Equal(1, Scalar<int>("SELECT COUNT(*) FROM StockMovementLines WHERE Id = @id", ("@id", line)));
    }

    [Fact]
    public void Ledger_ReferencedLocationReasonAndArticleCannotBeDeleted()
    {
        var (vendor, category) = InsertArticleParents();
        var article = InsertArticle(vendor, category);
        var location = InsertLocation("Ledger " + Guid.NewGuid().ToString("N")[..8]);
        var reason = InsertReason("Ledger Grund " + Guid.NewGuid().ToString("N")[..8]);
        var movement = InsertMovement(type: 1, status: 2, reason: reason, finalizedAt: DateTimeOffset.UtcNow);
        InsertEntry(movement, article, location, "1");

        Assert.Equal(ForeignKeyViolationOnDelete, Fails(() => Run("DELETE FROM StockLocations WHERE Id = @id", ("@id", location))).Number);
        Assert.Equal(ForeignKeyViolationOnDelete, Fails(() => Run("DELETE FROM Articles WHERE Id = @id", ("@id", article))).Number);
        Assert.Equal(ForeignKeyViolationOnDelete, Fails(() => Run("DELETE FROM MovementReasons WHERE Id = @id", ("@id", reason))).Number);
    }

    [Fact]
    public void StockMovementLocationReference_CannotDeleteLocation()
    {
        var location = InsertLocation("Verweis " + Guid.NewGuid().ToString("N")[..8]);
        var movement = InsertMovement(type: 1, status: 1);
        Run("INSERT INTO StockMovementLocations (MovementId, LocationId, Position) VALUES (@m, @l, 0)", ("@m", movement), ("@l", location));

        Assert.Equal(ForeignKeyViolationOnDelete, Fails(() => Run("DELETE FROM StockLocations WHERE Id = @id", ("@id", location))).Number);
    }

    [Fact]
    public void DeletingAMovement_CascadesToLinesLineCountsAndDeliveryLocations()
    {
        var (vendor, category) = InsertArticleParents();
        var article = InsertArticle(vendor, category);
        var location = InsertLocation("Kaskade " + Guid.NewGuid().ToString("N")[..8]);
        var movement = InsertMovement(type: 1, status: 1);
        Run("INSERT INTO StockMovementLocations (MovementId, LocationId, Position) VALUES (@m, @l, 0)", ("@m", movement), ("@l", location));
        var line = InsertLine(movement, 0, article);
        Run("INSERT INTO StockMovementLineCounts (LineId, LocationId, Quantity) VALUES (@line, @l, 2)", ("@line", line), ("@l", location));

        Run("DELETE FROM StockMovements WHERE Id = @id", ("@id", movement));

        Assert.Equal(0, Scalar<int>("SELECT COUNT(*) FROM StockMovementLines WHERE MovementId = @id", ("@id", movement)));
        Assert.Equal(0, Scalar<int>("SELECT COUNT(*) FROM StockMovementLineCounts WHERE LineId = @id", ("@id", line)));
        Assert.Equal(0, Scalar<int>("SELECT COUNT(*) FROM StockMovementLocations WHERE MovementId = @id", ("@id", movement)));
    }

    [Fact]
    public void StockEntriesDelta_CannotBeZero()
    {
        var (vendor, category) = InsertArticleParents();
        var article = InsertArticle(vendor, category);
        var location = InsertLocation("Delta Null " + Guid.NewGuid().ToString("N")[..8]);
        var movement = InsertMovement(type: 3, status: 2, finalizedAt: DateTimeOffset.UtcNow);

        Assert.Equal(CheckViolation, Fails(() => InsertEntry(movement, article, location, "0")).Number);
        InsertEntry(movement, article, location, "-0.5");
    }

    [Fact]
    public void Quantities_AreDecimal8Point3_UpToNinetyNineThousandNineHundredNinetyNineDotNineNineNine()
    {
        Assert.Equal(8, Scalar<byte>("SELECT precision FROM sys.columns WHERE object_id = OBJECT_ID('StockMovementLines') AND name = 'Quantity'"));
        Assert.Equal(3, Scalar<byte>("SELECT scale FROM sys.columns WHERE object_id = OBJECT_ID('StockMovementLines') AND name = 'Quantity'"));

        var (vendor, category) = InsertArticleParents();
        var article = InsertArticle(vendor, category);
        var movement = InsertMovement(type: 2, status: 1);
        InsertLine(movement, 0, article, quantity: 99999.999m);

        var second = InsertLine(movement, 1, InsertArticle(vendor, category), quantity: null);
        Assert.Contains(Fails(() => Run("UPDATE StockMovementLines SET Quantity = 100000 WHERE Id = @id", ("@id", second))).Number, new[] { CheckViolation, ArithmeticOverflow });
    }

    // ---- Label printing (feature 006, data-model.md) ----

    private (string Type, bool Nullable) ColumnShape(string table, string column)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT t.name, c.is_nullable FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id " +
            "WHERE c.object_id = OBJECT_ID(@table) AND c.name = @column";
        command.Parameters.AddWithValue("@table", table);
        command.Parameters.AddWithValue("@column", column);
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read(), $"Column {table}.{column} does not exist.");
        return (reader.GetString(0), reader.GetBoolean(1));
    }

    [Theory]
    [InlineData("ArticleEans", "IsMain", "bit", false)]
    [InlineData("ArticleEans", "AddedOrder", "bigint", false)]
    [InlineData("PrintJobs", "Id", "uniqueidentifier", false)]
    [InlineData("PrintJobs", "CreatedAt", "datetimeoffset", false)]
    [InlineData("PrintJobs", "ActorId", "nvarchar", false)]
    [InlineData("PrintJobs", "Items", "nvarchar", true)]
    [InlineData("PrintJobs", "ItemsHash", "binary", true)]
    [InlineData("PrintJobs", "ArticleCount", "int", false)]
    [InlineData("PrintJobs", "LabelCount", "int", false)]
    [InlineData("PrintJobs", "Status", "tinyint", false)]
    [InlineData("PrintJobs", "Reason", "varchar", true)]
    [InlineData("PrintJobs", "FetchedAt", "datetimeoffset", true)]
    [InlineData("PrintJobs", "CompletedAt", "datetimeoffset", true)]
    public void LabelPrintingColumns_HaveTheDocumentedTypeAndNullability(string table, string column, string type, bool nullable)
    {
        Assert.Equal((type, nullable), ColumnShape(table, column));
    }

    [Fact]
    public void ArticleEanIsMain_DefaultsToFalse()
    {
        var (vendor, category) = InsertArticleParents();
        var article = InsertArticle(vendor, category);
        InsertEan(article, "4006381333931");

        Assert.False(Scalar<bool>("SELECT IsMain FROM ArticleEans WHERE Ean = @e", ("@e", "4006381333931")));
    }

    [Fact]
    public void ArticleEanOneMain_SecondMainForTheSameArticleFails_OtherArticlesMayHaveOne()
    {
        var (vendor, category) = InsertArticleParents();
        var one = InsertArticle(vendor, category);
        var two = InsertArticle(vendor, category);
        Run("INSERT INTO ArticleEans (Ean, ArticleId, IsMain) VALUES (@e, @a, 1)", ("@e", "4006381333948"), ("@a", one));
        Run("INSERT INTO ArticleEans (Ean, ArticleId, IsMain) VALUES (@e, @a, 1)", ("@e", "55667788"), ("@a", two));

        var exception = Fails(() => Run("INSERT INTO ArticleEans (Ean, ArticleId, IsMain) VALUES (@e, @a, 1)", ("@e", "0036000291452"), ("@a", one)));

        Assert.Equal(UniqueIndexViolation, exception.Number);
        Assert.Contains("UX_ArticleEans_OneMain", exception.Message);
    }

    [Fact]
    public void ArticleEanOneMain_IndexIsFilteredOnIsMain()
    {
        Assert.Equal(1, Scalar<int>(
            "SELECT COUNT(*) FROM sys.indexes WHERE object_id = OBJECT_ID('ArticleEans') AND name = 'UX_ArticleEans_OneMain' AND is_unique = 1 AND has_filter = 1 AND filter_definition LIKE '%IsMain%=%1%'"));
    }

    [Fact]
    public void ArticleEanAddedOrder_DefaultsToTheSequence_AndIncreasesOnInsert()
    {
        var (vendor, category) = InsertArticleParents();
        var article = InsertArticle(vendor, category);
        InsertEan(article, "4006381333949");
        InsertEan(article, "44444441");

        var first = Scalar<long>("SELECT AddedOrder FROM ArticleEans WHERE Ean = @e", ("@e", "4006381333949"));
        var second = Scalar<long>("SELECT AddedOrder FROM ArticleEans WHERE Ean = @e", ("@e", "44444441"));
        Assert.True(second > first);
        Assert.Equal(1, Scalar<int>(
            "SELECT COUNT(*) FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id " +
            "WHERE dc.parent_object_id = OBJECT_ID('ArticleEans') AND c.name = 'AddedOrder' AND dc.definition LIKE '%ArticleEanOrder%'"));
    }

    [Fact]
    public void ArticleEanOrder_IsANoCacheSequenceThatDoesNotCycle()
    {
        Assert.Equal(1, Scalar<int>("SELECT CONVERT(int, start_value) FROM sys.sequences WHERE name = 'ArticleEanOrder'"));
        Assert.Equal(1, Scalar<int>("SELECT CONVERT(int, increment) FROM sys.sequences WHERE name = 'ArticleEanOrder'"));
        Assert.Equal("bigint", Scalar<string>("SELECT TYPE_NAME(system_type_id) FROM sys.sequences WHERE name = 'ArticleEanOrder'"));
        Assert.False(Scalar<bool>("SELECT is_cycling FROM sys.sequences WHERE name = 'ArticleEanOrder'"));
        Assert.False(Scalar<bool>("SELECT is_cached FROM sys.sequences WHERE name = 'ArticleEanOrder'"));
    }

    [Fact]
    public void ArticleEanAddedOrder_HasTheArticleIndex()
    {
        Assert.Equal(1, Scalar<int>(
            "SELECT COUNT(*) FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id " +
            "JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id " +
            "WHERE i.object_id = OBJECT_ID('ArticleEans') AND i.name = 'IX_ArticleEans_ArticleId_AddedOrder' AND ic.key_ordinal = 2 AND c.name = 'AddedOrder'"));
    }

    private void InsertPrintJob(int articleCount = 1, int labelCount = 1, byte status = 0) =>
        Run(
            "INSERT INTO PrintJobs (Id, CreatedAt, ActorId, Items, ItemsHash, ArticleCount, LabelCount, Status) " +
            "VALUES (@id, SYSDATETIMEOFFSET(), 'actor-1', N'[]', @hash, @a, @l, @s)",
            ("@id", Guid.NewGuid()), ("@hash", new byte[32]), ("@a", articleCount), ("@l", labelCount), ("@s", status));

    [Fact]
    public void PrintJobs_CountBoundariesAndStatusRangeAreAccepted()
    {
        InsertPrintJob(articleCount: 1, labelCount: 1, status: 0);
        InsertPrintJob(articleCount: 500, labelCount: 25000, status: 4);
    }

    [Theory]
    [InlineData(0, 1, (byte)0)]
    [InlineData(501, 1, (byte)0)]
    [InlineData(1, 0, (byte)0)]
    [InlineData(1, 25001, (byte)0)]
    [InlineData(1, 1, (byte)5)]
    public void PrintJobs_OutsideTheChecks_IsRefused(int articleCount, int labelCount, byte status)
    {
        var exception = Fails(() => InsertPrintJob(articleCount, labelCount, status));

        Assert.Equal(CheckViolation, exception.Number);
    }

    [Fact]
    public void PrintJobs_HasTheCreatedAtIndex()
    {
        Assert.Equal(1, Scalar<int>(
            "SELECT COUNT(*) FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id " +
            "JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id " +
            "WHERE i.object_id = OBJECT_ID('PrintJobs') AND i.name = 'IX_PrintJobs_CreatedAt' AND c.name = 'CreatedAt'"));
    }

    // ---- Inventory (feature 007, data-model.md) ----

    /// <summary>The fixed reason "Inventur" (<c>FixedKind = 5</c>), seeded by the migration.</summary>
    private static readonly Guid InventoryReasonId = Guid.Parse("00000000-0000-7000-8000-000000000005");

    private Guid InsertRun(Guid location, byte status = 1, Guid? movement = null, DateTimeOffset? bookedAt = null)
    {
        var id = Guid.NewGuid();
        Run(
            """
            INSERT INTO InventoryRuns (Id, LocationId, InventoryDate, CutoffAt, Status, MovementId,
                CreatedAt, CreatedById, CreatedByName, LastChangedAt, LastChangedById, LastChangedByName, BookedAt, BookedByName)
            VALUES (@id, @location, '2026-12-31', @cutoff, @status, @movement,
                SYSDATETIMEOFFSET(), 'user-1', 'Erika Test', SYSDATETIMEOFFSET(), 'user-1', 'Erika Test', @bookedAt, @bookedByName)
            """,
            ("@id", id), ("@location", location), ("@cutoff", new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.FromHours(1))),
            ("@status", status), ("@movement", (object?)movement ?? DBNull.Value),
            ("@bookedAt", (object?)bookedAt ?? DBNull.Value), ("@bookedByName", bookedAt is null ? DBNull.Value : "Erika Test"));
        return id;
    }

    private Guid InsertInventoryEntry(Guid run, Guid article, string quantity = "1", string valuation = "1.00")
    {
        var id = Guid.NewGuid();
        Run(
            $"""
            INSERT INTO InventoryEntries (Id, RunId, ArticleId, Quantity, Valuation, IsValuationAdjusted,
                CreatedAt, CreatedById, CreatedByName, LastChangedAt, LastChangedById, LastChangedByName)
            VALUES (@id, @run, @article, {quantity}, {valuation}, 0, SYSDATETIMEOFFSET(), 'user-1', 'Erika Test', SYSDATETIMEOFFSET(), 'user-1', 'Erika Test')
            """,
            ("@id", id), ("@run", run), ("@article", article));
        return id;
    }

    /// <summary>The precision and scale of a column as <c>p,s</c>.</summary>
    private string Precision(string table, string column) =>
        Scalar<string>(
            "SELECT CONCAT(c.precision, ',', c.scale) FROM sys.columns c WHERE c.object_id = OBJECT_ID(@table) AND c.name = @column",
            ("@table", table), ("@column", column));

    /// <summary>The key columns of every index of a table, in key order, as comma-separated lists (included columns excluded).</summary>
    private List<string> IndexKeys(string table)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT STRING_AGG(c.name, ',') WITHIN GROUP (ORDER BY ic.key_ordinal)
            FROM sys.indexes i
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal > 0
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.object_id = OBJECT_ID(@table)
            GROUP BY i.object_id, i.index_id
            """;
        command.Parameters.AddWithValue("@table", table);
        using var reader = command.ExecuteReader();
        var keys = new List<string>();
        while (reader.Read())
        {
            keys.Add(reader.GetString(0));
        }

        return keys;
    }

    [Fact]
    public void InventoryRun_OnlyOneUnbookedRunPerLocation_BookedRunsDoNotCount()
    {
        var location = InsertLocation("Inventur Eins " + Guid.NewGuid().ToString("N")[..8]);
        var open = InsertRun(location);

        AssertUnique(Fails(() => InsertRun(location)));
        AssertUnique(Fails(() => InsertRun(location, status: 2)));

        var correction = InsertMovement(type: 3, status: 2, finalizedAt: DateTimeOffset.UtcNow);
        Run(
            "UPDATE InventoryRuns SET Status = 3, MovementId = @movement, BookedAt = SYSDATETIMEOFFSET(), BookedByName = 'Erika Test' WHERE Id = @id",
            ("@id", open), ("@movement", correction));

        InsertRun(location);
    }

    [Fact]
    public void InventoryRun_BookedExactlyWhenMovementAndBookedAtAreSet()
    {
        var location = InsertLocation("Inventur Status " + Guid.NewGuid().ToString("N")[..8]);
        var correction = InsertMovement(type: 3, status: 2, finalizedAt: DateTimeOffset.UtcNow);

        Assert.Equal(CheckViolation, Fails(() => InsertRun(location, status: 3)).Number);
        Assert.Equal(CheckViolation, Fails(() => InsertRun(location, status: 1, movement: correction)).Number);
        Assert.Equal(CheckViolation, Fails(() => InsertRun(location, status: 3, movement: correction)).Number);

        InsertRun(location, status: 3, movement: correction, bookedAt: DateTimeOffset.UtcNow);
    }

    [Fact]
    public void InventoryRun_DateCutoffAndStatusHaveTheDocumentedTypes()
    {
        Assert.Equal("date", Scalar<string>("SELECT t.name FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id WHERE c.object_id = OBJECT_ID('InventoryRuns') AND c.name = 'InventoryDate'"));
        Assert.Equal("datetimeoffset", Scalar<string>("SELECT t.name FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id WHERE c.object_id = OBJECT_ID('InventoryRuns') AND c.name = 'CutoffAt'"));
        Assert.Equal("tinyint", Scalar<string>("SELECT t.name FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id WHERE c.object_id = OBJECT_ID('InventoryRuns') AND c.name = 'Status'"));
    }

    [Fact]
    public void InventoryEntryQuantity_IsDecimal8Point3_PositiveUpTo99999Point999()
    {
        Assert.Equal("8,3", Precision("InventoryEntries", "Quantity"));
        var (vendor, category) = InsertArticleParents();
        var location = InsertLocation("Inventur Menge " + Guid.NewGuid().ToString("N")[..8]);
        var run = InsertRun(location);
        var article = InsertArticle(vendor, category);

        Assert.Equal(CheckViolation, Fails(() => InsertInventoryEntry(run, article, quantity: "0")).Number);
        Assert.Equal(CheckViolation, Fails(() => InsertInventoryEntry(run, article, quantity: "-1")).Number);
        Assert.Contains(Fails(() => InsertInventoryEntry(run, article, quantity: "100000")).Number, new[] { CheckViolation, ArithmeticOverflow });

        InsertInventoryEntry(run, article, quantity: "99999.999");
    }

    [Fact]
    public void InventoryEntryValuation_IsDecimal7Point2_NonNegativeUpTo99999Point99()
    {
        Assert.Equal("7,2", Precision("InventoryEntries", "Valuation"));
        var (vendor, category) = InsertArticleParents();
        var location = InsertLocation("Inventur Wert " + Guid.NewGuid().ToString("N")[..8]);
        var run = InsertRun(location);
        var article = InsertArticle(vendor, category);

        Assert.Equal(CheckViolation, Fails(() => InsertInventoryEntry(run, article, valuation: "-0.01")).Number);
        Assert.Contains(Fails(() => InsertInventoryEntry(run, article, valuation: "100000.00")).Number, new[] { CheckViolation, ArithmeticOverflow });

        InsertInventoryEntry(run, article, valuation: "0.00");
        InsertInventoryEntry(run, article, valuation: "99999.99");
    }

    [Fact]
    public void DeletingARun_CascadesToItsEntries()
    {
        var (vendor, category) = InsertArticleParents();
        var location = InsertLocation("Inventur Kaskade " + Guid.NewGuid().ToString("N")[..8]);
        var run = InsertRun(location);
        InsertInventoryEntry(run, InsertArticle(vendor, category));
        InsertInventoryEntry(run, InsertArticle(vendor, category));

        Run("DELETE FROM InventoryRuns WHERE Id = @id", ("@id", run));

        Assert.Equal(0, Scalar<int>("SELECT COUNT(*) FROM InventoryEntries WHERE RunId = @id", ("@id", run)));
    }

    [Fact]
    public void DeletingAnArticleWithAnEntry_IsRefused()
    {
        var (vendor, category) = InsertArticleParents();
        var location = InsertLocation("Inventur Artikel " + Guid.NewGuid().ToString("N")[..8]);
        var run = InsertRun(location);
        var article = InsertArticle(vendor, category);
        InsertInventoryEntry(run, article);

        Assert.Equal(ForeignKeyViolation, Fails(() => Run("DELETE FROM Articles WHERE Id = @id", ("@id", article))).Number);
    }

    [Fact]
    public void InventoryBookingLines_KeyIsRunAndArticle_WithoutAForeignKeyOnTheArticle()
    {
        var location = InsertLocation("Inventur Snapshot " + Guid.NewGuid().ToString("N")[..8]);
        var run = InsertRun(location);
        var article = Guid.NewGuid();
        const string Insert = """
            INSERT INTO InventoryBookingLines (RunId, ArticleId, ArticleName, ManufacturerNumber, VendorName, CalculationFactor, UnitValue,
                ValueBasis, StockBefore, Counted, CountedValue, Change)
            VALUES (@run, @article, 'Gelöschter Artikel', NULL, 'Lieferant', 2.00, 1.50, 1, 3.000, 2.000, 3.00, -1.000)
            """;

        Run(Insert, ("@run", run), ("@article", article));

        AssertUnique(Fails(() => Run(Insert, ("@run", run), ("@article", article))));
        Assert.Equal(0, Scalar<int>(
            "SELECT COUNT(*) FROM sys.foreign_key_columns fk JOIN sys.columns c ON c.object_id = fk.parent_object_id AND c.column_id = fk.parent_column_id WHERE fk.parent_object_id = OBJECT_ID('InventoryBookingLines') AND c.name = 'ArticleId'"));
    }

    [Fact]
    public void InventoryBookingLines_HaveTheDocumentedPrecisions()
    {
        Assert.Equal("3,2", Precision("InventoryBookingLines", "CalculationFactor"));
        Assert.Equal("7,2", Precision("InventoryBookingLines", "UnitValue"));
        Assert.Equal("9,3", Precision("InventoryBookingLines", "StockBefore"));
        Assert.Equal("9,3", Precision("InventoryBookingLines", "Counted"));
        Assert.Equal("12,2", Precision("InventoryBookingLines", "CountedValue"));
        Assert.Equal("9,3", Precision("InventoryBookingLines", "Change"));
    }

    [Fact]
    public void ArticleValuation_IsDecimal7Point2_NullableAndNoneByDefault()
    {
        Assert.Equal("7,2", Precision("Articles", "Valuation"));
        Assert.Equal(1, Scalar<int>("SELECT CAST(is_nullable AS int) FROM sys.columns WHERE object_id = OBJECT_ID('Articles') AND name = 'Valuation'"));

        var (vendor, category) = InsertArticleParents();
        var article = InsertArticle(vendor, category);
        Assert.Equal(DBNull.Value, Scalar<object>("SELECT Valuation FROM Articles WHERE Id = @id", ("@id", article)));

        Run("UPDATE Articles SET Valuation = 99999.99 WHERE Id = @id", ("@id", article));
    }

    [Fact]
    public void StockEntriesEffectiveAt_IsNotNullWithADefault_AndTheIndexIncludesIt()
    {
        Assert.Equal(0, Scalar<int>("SELECT CAST(is_nullable AS int) FROM sys.columns WHERE object_id = OBJECT_ID('StockEntries') AND name = 'EffectiveAt'"));
        Assert.Equal("datetimeoffset", Scalar<string>("SELECT t.name FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id WHERE c.object_id = OBJECT_ID('StockEntries') AND c.name = 'EffectiveAt'"));
        Assert.Equal(1, Scalar<int>(
            "SELECT COUNT(*) FROM sys.default_constraints d JOIN sys.columns c ON c.default_object_id = d.object_id WHERE d.parent_object_id = OBJECT_ID('StockEntries') AND c.name = 'EffectiveAt'"));

        var (vendor, category) = InsertArticleParents();
        var location = InsertLocation("Wirksam " + Guid.NewGuid().ToString("N")[..8]);
        var movement = InsertMovement(type: 1, status: 2, finalizedAt: DateTimeOffset.UtcNow, vendor: vendor);
        InsertEntry(movement, InsertArticle(vendor, category), location, "1");

        var keys = IndexKeys("StockEntries");
        Assert.Contains("LocationId,ArticleId,EffectiveAt", keys);
        Assert.DoesNotContain("LocationId,ArticleId", keys);
    }

    [Fact]
    public void StockMovementsEffectiveAt_IsNullable_AndTheListIndexIsByEffectiveAt()
    {
        Assert.Equal(1, Scalar<int>("SELECT CAST(is_nullable AS int) FROM sys.columns WHERE object_id = OBJECT_ID('StockMovements') AND name = 'EffectiveAt'"));
        Assert.Equal("datetimeoffset", Scalar<string>("SELECT t.name FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id WHERE c.object_id = OBJECT_ID('StockMovements') AND c.name = 'EffectiveAt'"));
        Assert.Contains("Status,EffectiveAt,Id", IndexKeys("StockMovements"));
        Assert.DoesNotContain("Status,FinalizedAt,Id", IndexKeys("StockMovements"));
    }

    [Fact]
    public void StockMovementInventoryRunId_IsUniqueWhereNotNull_AndReferencesARun()
    {
        var location = InsertLocation("Inventur Buchung " + Guid.NewGuid().ToString("N")[..8]);
        var run = InsertRun(location);
        var first = InsertMovement(type: 3, status: 2, finalizedAt: DateTimeOffset.UtcNow);
        var second = InsertMovement(type: 3, status: 2, finalizedAt: DateTimeOffset.UtcNow);
        var unrelated = Guid.NewGuid();

        Assert.Equal(ForeignKeyViolation, Fails(() => Run("UPDATE StockMovements SET InventoryRunId = @run WHERE Id = @id", ("@run", unrelated), ("@id", first))).Number);
        Run("UPDATE StockMovements SET InventoryRunId = @run WHERE Id = @id", ("@run", run), ("@id", first));
        AssertUnique(Fails(() => Run("UPDATE StockMovements SET InventoryRunId = @run WHERE Id = @id", ("@run", run), ("@id", second))));
        InsertMovement(type: 3, status: 2, finalizedAt: DateTimeOffset.UtcNow);
    }

    [Fact]
    public void InventoryReason_IsSeededAsFixedKind5_ActiveWithACreatedEntryByTheSystem()
    {
        Assert.Equal(1, Scalar<int>(
            "SELECT COUNT(*) FROM MovementReasons WHERE Id = @id AND Name = 'Inventur' AND FixedKind = 5 AND IsActive = 1",
            ("@id", InventoryReasonId)));
        Assert.Equal(1, Scalar<int>(
            "SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = 6 AND EntityId = @id AND Event = 0 AND ActorId = 'system' AND ActorName = 'System'",
            ("@id", InventoryReasonId)));
    }

    [Fact]
    public async Task Migration_BackFillsEffectiveAtFromFinalizedAt_ForRowsWrittenBefore()
    {
        // Roll the database back to the migration before AddInventory, write rows as feature 005 did, apply the migrations again.
        var finalizedAt = new DateTimeOffset(2026, 2, 3, 10, 15, 0, TimeSpan.Zero);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var migrations = db.Database.GetMigrations().ToList();
        var before = migrations[migrations.FindIndex(m => m.EndsWith("_AddInventory", StringComparison.Ordinal)) - 1];
        await db.Database.MigrateAsync(before);
        try
        {
            var (vendor, category) = InsertArticleParents();
            var location = InsertLocation("Backfill " + Guid.NewGuid().ToString("N")[..8]);
            var article = InsertArticle(vendor, category);
            var finalized = InsertMovement(type: 1, status: 2, reason: MovementReason.PurchaseId, vendor: vendor, finalizedAt: finalizedAt, setEffectiveAt: false);
            InsertEntry(finalized, article, location, "2");
            var draft = InsertMovement(type: 1, status: 1, vendor: vendor, setEffectiveAt: false);

            await db.Database.MigrateAsync();

            Assert.Equal(1, Scalar<int>("SELECT COUNT(*) FROM StockMovements WHERE Id = @id AND EffectiveAt = FinalizedAt", ("@id", finalized)));
            Assert.Equal(1, Scalar<int>(
                "SELECT COUNT(*) FROM StockEntries e JOIN StockMovements m ON m.Id = e.MovementId WHERE m.Id = @id AND e.EffectiveAt = m.FinalizedAt",
                ("@id", finalized)));
            Assert.Equal(1, Scalar<int>("SELECT COUNT(*) FROM StockMovements WHERE Id = @id AND EffectiveAt IS NULL", ("@id", draft)));
        }
        finally
        {
            await db.Database.MigrateAsync();
        }
    }

    [Fact]
    public async Task Migration_RepairsImportedMovementsWithoutEffectiveAt_AndFillsTheStockView()
    {
        // Roll back to the migration before AddReadIndexes, write rows as kilian-import did before its fix (no movement EffectiveAt,
        // ledger stamped by the column default), apply the migrations again.
        var finalizedAt = new DateTimeOffset(2019, 5, 6, 8, 30, 0, TimeSpan.Zero);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var migrations = db.Database.GetMigrations().ToList();
        var before = migrations[migrations.FindIndex(m => m.EndsWith("_AddReadIndexes", StringComparison.Ordinal)) - 1];
        await db.Database.MigrateAsync(before);
        try
        {
            var (vendor, category) = InsertArticleParents();
            var location = InsertLocation("Repair " + Guid.NewGuid().ToString("N")[..8]);
            var article = InsertArticle(vendor, category);
            var imported = InsertMovement(type: 1, status: 2, reason: MovementReason.PurchaseId, vendor: vendor, finalizedAt: finalizedAt, setEffectiveAt: false);
            InsertEntry(imported, article, location, "2");
            InsertEntry(imported, article, location, "3");

            await db.Database.MigrateAsync();

            Assert.Equal(1, Scalar<int>("SELECT COUNT(*) FROM StockMovements WHERE Id = @id AND EffectiveAt = FinalizedAt", ("@id", imported)));
            Assert.Equal(2, Scalar<int>("SELECT COUNT(*) FROM StockEntries WHERE MovementId = @id AND EffectiveAt = @at", ("@id", imported), ("@at", finalizedAt)));
            Assert.Equal(5m, Scalar<decimal>(
                "SELECT Quantity FROM ArticleLocationStock WITH (NOEXPAND) WHERE ArticleId = @a AND LocationId = @l", ("@a", article), ("@l", location)));
        }
        finally
        {
            await db.Database.MigrateAsync();
        }
    }
}
