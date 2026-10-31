using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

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
}
