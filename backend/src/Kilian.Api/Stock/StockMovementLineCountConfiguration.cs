using Kilian.Api.StockLocations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Stock;

public sealed class StockMovementLineCountConfiguration : IEntityTypeConfiguration<StockMovementLineCount>
{
    public void Configure(EntityTypeBuilder<StockMovementLineCount> count)
    {
        count.ToTable("StockMovementLineCounts");
        count.HasKey(c => new { c.LineId, c.LocationId });
        count.Property(c => c.Quantity).HasPrecision(8, 3);
        count.HasOne<StockMovementLine>().WithMany(l => l.Counts).HasForeignKey(c => c.LineId).OnDelete(DeleteBehavior.Cascade);
        count.HasOne<StockLocation>().WithMany().HasForeignKey(c => c.LocationId).OnDelete(DeleteBehavior.NoAction);
    }
}
