using Kilian.Api.StockLocations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Stock;

public sealed class StockMovementLocationConfiguration : IEntityTypeConfiguration<StockMovementLocation>
{
    public void Configure(EntityTypeBuilder<StockMovementLocation> entry)
    {
        entry.ToTable("StockMovementLocations");
        entry.HasKey(l => new { l.MovementId, l.LocationId });
        entry.HasOne<StockMovement>().WithMany(m => m.Locations).HasForeignKey(l => l.MovementId).OnDelete(DeleteBehavior.Cascade);
        entry.HasOne<StockLocation>().WithMany().HasForeignKey(l => l.LocationId).OnDelete(DeleteBehavior.NoAction);
    }
}
