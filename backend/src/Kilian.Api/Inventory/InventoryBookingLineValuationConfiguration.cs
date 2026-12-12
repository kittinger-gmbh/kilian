using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Inventory;

public sealed class InventoryBookingLineValuationConfiguration : IEntityTypeConfiguration<InventoryBookingLineValuation>
{
    public void Configure(EntityTypeBuilder<InventoryBookingLineValuation> valuation)
    {
        valuation.ToTable("InventoryBookingLineValuations");
        valuation.HasKey(v => new { v.RunId, v.ArticleId, v.Position });
        valuation.Property(v => v.UnitValue).HasPrecision(7, 2);
        valuation.Property(v => v.Counted).HasPrecision(9, 3);
        valuation.Property(v => v.CountedValue).HasPrecision(12, 2);
    }
}
