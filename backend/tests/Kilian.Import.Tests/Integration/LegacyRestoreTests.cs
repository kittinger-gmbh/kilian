using Kilian.Import.Legacy;
using Kilian.Import.Tests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Import.Tests.Integration;

/// <summary>
/// Restore of a legacy backup on the test server, the reader's view of it, and the missing-column precondition
/// (FR-004, FR-005, FR-020). Needs <c>KILIAN_TEST_SQL</c>.
/// </summary>
public sealed class LegacyRestoreTests
{
    [Fact]
    public async Task RestoredDatabaseIsReadableUnderARandomName()
    {
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean();
        var backupPath = await source.BackupAsync();

        await using var restore = await LegacyRestore.RestoreAsync(TestSql.ServerConnectionString, backupPath);

        Assert.StartsWith("kilian_legacy_", restore.DatabaseName, StringComparison.Ordinal);
        Assert.NotEqual(source.DatabaseName, restore.DatabaseName);

        await using var connection = new SqlConnection(restore.ConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT COUNT(*) FROM [vendor]", connection);
        Assert.Equal(3, Convert.ToInt32(await command.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task ReaderReturnsExactlyTheRowsOfTheBuilder()
    {
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean();
        var backupPath = await source.BackupAsync();
        await using var restore = await LegacyRestore.RestoreAsync(TestSql.ServerConnectionString, backupPath);

        var data = await LegacyReader.ReadAsync(restore.ConnectionString);

        Assert.Equal(
            new (int, int)[] { (1, 20), (2, 10) },
            data.TaxRates.Select(rate => (rate.OldId, rate.Percentage)));
        Assert.Equal(
            new (int?, int?)[] { (4000, 1), (4001, 2) },
            data.Accounts.Select(account => (account.AccountNumber, account.TaxRateOldId)));
        Assert.Equal(
            new (int, string, decimal?)[] { (1, "Schaut", 2.5m), (2, "Mayer", 2.0m), (3, "Stolz", 3.0m) },
            data.Vendors.Select(vendor => (vendor.OldId, vendor.Name, vendor.Factor)));
        Assert.Equal(
            new (int, int?, string, int?)[]
            {
                (1, null, "Schuhe", 4000),
                (2, 1, "Herren", 4000),
                (3, 1, "Damen", 4000),
                (4, null, "Taschen", 4001),
                (5, 4, "Rucksäcke", 4001),
            },
            data.Categories.Select(category => (category.OldId, category.ParentOldId, category.Name, category.AccountNumber)));

        Assert.Equal(12, data.Articles.Count);
        var sneaker = data.Articles.Single(article => article.OldId == 1);
        Assert.Equal("4012345678901", sneaker.Ean);
        Assert.Equal("A-100", sneaker.ManufacturerNumber);
        Assert.Equal("Sneaker Weiß", sneaker.Name);
        Assert.Equal(1, sneaker.VendorOldId);
        Assert.Equal(2, sneaker.CategoryOldId);
        Assert.Equal(40.00m, sneaker.BuyingPrice);
        Assert.Equal(79.90m, sneaker.SellingPrice);
        Assert.Equal(new DateTime(2020, 1, 1, 8, 0, 0), sneaker.CreatedAt);

        var jacket = data.Articles.Single(article => article.OldId == 4);
        Assert.Null(jacket.BuyingPrice);
        Assert.Equal("Lederjacke Größe 42", jacket.Name);

        var withoutEan = data.Articles.Single(article => article.OldId == 8);
        Assert.Null(withoutEan.Ean);

        Assert.Equal(8, data.Locations.Count);
        Assert.True(data.Locations.Single(location => location.OldId == 44).IsBookkeeping);
        Assert.False(data.Locations.Single(location => location.OldId == 4).IsBookkeeping);
        var box = data.Locations.Single(location => location.OldId == 13);
        Assert.Equal("Weihnachten 2", box.Label);
        Assert.Equal("KIST-13", box.Barcode);

        Assert.Equal(3, data.Movements.Count);
        var receipt = data.Movements.Single(movement => movement.OldId == 1);
        Assert.Equal(1, receipt.ArticleOldId);
        Assert.Equal(1, receipt.FromOldId);
        Assert.Equal(4, receipt.ToOldId);
        Assert.Equal(5.0m, receipt.Amount);
        Assert.Equal(new DateTime(2020, 3, 2, 9, 0, 0), receipt.Timestamp);
        Assert.Equal("Wareneingang", receipt.Comment);
        Assert.Equal("Chris", receipt.User);
        Assert.Null(data.Movements.Single(movement => movement.OldId == 3).User);

        // Only rows with a price above zero: row 2 (price 0) and row 4 (no price) are left out.
        Assert.Equal(
            new (int, decimal)[] { (1, 39.50m), (2, 41.00m) },
            data.StocktakePrices.Select(price => (price.ArticleOldId, price.Price)));
    }

    [Fact]
    public async Task BackupWithoutStockCommentIsAPreconditionError()
    {
        await using var source = await LegacyDatabaseBuilder.CreateAsync(("stock", "comment"));
        source.Clean();
        var backupPath = await source.BackupAsync();
        await using var restore = await LegacyRestore.RestoreAsync(TestSql.ServerConnectionString, backupPath);

        var exception = await Assert.ThrowsAsync<LegacyPreconditionException>(
            () => LegacyReader.ReadAsync(restore.ConnectionString));

        Assert.Contains("stock.comment", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RestoredDatabaseIsDroppedOnDispose()
    {
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean();
        var backupPath = await source.BackupAsync();
        var restore = await LegacyRestore.RestoreAsync(TestSql.ServerConnectionString, backupPath);
        var name = restore.DatabaseName;
        Assert.True(await TestSql.DatabaseExistsAsync(name));

        await restore.DisposeAsync();

        Assert.False(await TestSql.DatabaseExistsAsync(name));
    }
}
