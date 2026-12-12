using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Inventory;

public sealed class InventoryBookingLineConfiguration : IEntityTypeConfiguration<InventoryBookingLine>
{
    public void Configure(EntityTypeBuilder<InventoryBookingLine> line)
    {
        line.ToTable("InventoryBookingLines");
        line.HasKey(l => new { l.RunId, l.ArticleId });
        line.Property(l => l.ArticleName).HasMaxLength(InventoryBookingLine.ArticleNameMaxLength).IsRequired();
        line.Property(l => l.ManufacturerNumber).HasMaxLength(InventoryBookingLine.ManufacturerNumberMaxLength);
        line.Property(l => l.VendorName).HasMaxLength(InventoryBookingLine.VendorNameMaxLength).IsRequired();
        line.Property(l => l.CalculationFactor).HasPrecision(3, 2);
        line.Property(l => l.UnitValue).HasPrecision(7, 2);
        line.Property(l => l.ValueBasis).HasConversion<byte>().HasColumnType("tinyint");
        line.Property(l => l.StockBefore).HasPrecision(9, 3);
        line.Property(l => l.Counted).HasPrecision(9, 3);
        line.Property(l => l.CountedValue).HasPrecision(12, 2);
        line.Property(l => l.Change).HasPrecision(9, 3);
        line.Property(l => l.Eans).HasMaxLength(InventoryBookingLine.EansMaxLength).IsUnicode(false).IsRequired().HasDefaultValue("");
        line.HasMany(l => l.Valuations).WithOne().HasForeignKey(v => new { v.RunId, v.ArticleId }).OnDelete(DeleteBehavior.Cascade);
        line.HasOne<InventoryRun>().WithMany().HasForeignKey(l => l.RunId).OnDelete(DeleteBehavior.Cascade);
    }
}
