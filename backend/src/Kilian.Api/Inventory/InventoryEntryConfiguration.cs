using Kilian.Api.Articles;
using Kilian.Api.Stock;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Inventory;

public sealed class InventoryEntryConfiguration : IEntityTypeConfiguration<InventoryEntry>
{
    public void Configure(EntityTypeBuilder<InventoryEntry> entry)
    {
        entry.ToTable("InventoryEntries", table =>
        {
            table.HasCheckConstraint("CK_InventoryEntries_Quantity", "[Quantity] > 0");
            table.HasCheckConstraint("CK_InventoryEntries_Valuation", "[Valuation] >= 0");
        });
        entry.HasKey(e => e.Id);
        entry.Property(e => e.Id).ValueGeneratedNever();
        entry.Property(e => e.Quantity).HasPrecision(8, 3);
        entry.Property(e => e.Valuation).HasPrecision(7, 2);
        entry.Property(e => e.CreatedById).HasMaxLength(InventoryRun.CreatedByIdMaxLength).IsRequired();
        entry.Property(e => e.CreatedByName).HasMaxLength(InventoryRun.CreatedByNameMaxLength).IsRequired();
        entry.Property(e => e.LastChangedById).HasMaxLength(InventoryRun.CreatedByIdMaxLength).IsRequired();
        entry.Property(e => e.LastChangedByName).HasMaxLength(InventoryRun.CreatedByNameMaxLength).IsRequired();
        entry.Property(e => e.RowVersion).IsRowVersion();
        entry.HasIndex(e => new { e.RunId, e.CreatedAt, e.Id }).IsDescending(false, true, true);
        entry.HasIndex(e => new { e.RunId, e.ArticleId }).IncludeProperties(e => new { e.Quantity, e.Valuation });
        entry.HasIndex(e => new { e.ArticleId, e.IsValuationAdjusted }).IncludeProperties(e => e.RunId);
        entry.HasOne<InventoryRun>().WithMany().HasForeignKey(e => e.RunId).OnDelete(DeleteBehavior.Cascade);
        entry.HasOne<Article>().WithMany().HasForeignKey(e => e.ArticleId).OnDelete(DeleteBehavior.NoAction);
    }
}
