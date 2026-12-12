using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Stock;

public sealed class ArticleLocationStockConfiguration : IEntityTypeConfiguration<ArticleLocationStock>
{
    public void Configure(EntityTypeBuilder<ArticleLocationStock> stock)
    {
        // The indexed view is created by the migration (AddReadIndexes); NOEXPAND makes every edition read its stored rows instead of
        // summing the ledger again.
        stock.HasNoKey();
        stock.ToTable((string?)null);
        stock.ToSqlQuery("SELECT [ArticleId], [LocationId], [Quantity] FROM [dbo].[ArticleLocationStock] WITH (NOEXPAND)");
        stock.Property(s => s.Quantity).HasPrecision(18, 3);
    }
}
