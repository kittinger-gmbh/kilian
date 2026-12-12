using Kilian.Api.Articles;
using Kilian.Api.StockLocations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Stock;

public sealed class StockMovementLineConfiguration : IEntityTypeConfiguration<StockMovementLine>
{
    public void Configure(EntityTypeBuilder<StockMovementLine> line)
    {
        line.ToTable("StockMovementLines");
        line.HasKey(l => l.Id);
        line.Property(l => l.Id).ValueGeneratedNever();
        line.Property(l => l.ArticleName).HasMaxLength(Article.NameMaxLength).IsRequired();
        line.Property(l => l.EnteredAs).HasConversion<byte?>().HasColumnType("tinyint");
        line.Property(l => l.Quantity).HasPrecision(8, 3);
        line.Property(l => l.BaseStock).HasPrecision(9, 3);
        // NULL counts as a value (a transfer line has no location); HasFilter(null) removes EF's default "IS NOT NULL" filter.
        line.HasIndex(l => new { l.MovementId, l.ArticleId, l.LocationId }).IsUnique().HasFilter(null).IncludeProperties(l => l.Quantity);
        line.HasIndex(l => l.ArticleId);
        // The Von/Nach filters of the movement list: the correction lines at one location (only correction lines have a location).
        line.HasIndex(l => new { l.LocationId, l.MovementId }).IncludeProperties(l => l.Quantity);
        line.HasOne<StockMovement>().WithMany(m => m.Lines).HasForeignKey(l => l.MovementId).OnDelete(DeleteBehavior.Cascade);
        line.HasOne<Article>().WithMany().HasForeignKey(l => l.ArticleId).OnDelete(DeleteBehavior.SetNull);
        line.HasOne<StockLocation>().WithMany().HasForeignKey(l => l.LocationId).OnDelete(DeleteBehavior.NoAction);
    }
}
