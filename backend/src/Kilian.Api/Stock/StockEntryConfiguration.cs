using Kilian.Api.Articles;
using Kilian.Api.StockLocations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Stock;

public sealed class StockEntryConfiguration : IEntityTypeConfiguration<StockEntry>
{
    public void Configure(EntityTypeBuilder<StockEntry> entry)
    {
        entry.ToTable("StockEntries", table => table.HasCheckConstraint("CK_StockEntries_Delta", "[Delta] <> 0"));
        entry.HasKey(e => e.Id);
        entry.Property(e => e.Id).UseIdentityColumn();
        entry.Property(e => e.Delta).HasPrecision(8, 3);
        entry.Property(e => e.EffectiveAt).HasDefaultValueSql("SYSUTCDATETIME()");
        entry.HasIndex(e => e.MovementId);
        // Also covers the article's movement list (the movement of each row) without a lookup per ledger row.
        entry.HasIndex(e => new { e.ArticleId, e.LocationId }).IncludeProperties(e => new { e.Delta, e.MovementId, e.EffectiveAt });
        entry.HasIndex(e => new { e.LocationId, e.ArticleId, e.EffectiveAt }).IncludeProperties(e => e.Delta);
        entry.HasOne<StockMovement>().WithMany().HasForeignKey(e => e.MovementId).OnDelete(DeleteBehavior.NoAction);
        entry.HasOne<Article>().WithMany().HasForeignKey(e => e.ArticleId).OnDelete(DeleteBehavior.NoAction);
        entry.HasOne<StockLocation>().WithMany().HasForeignKey(e => e.LocationId).OnDelete(DeleteBehavior.NoAction);
    }
}
