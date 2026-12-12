using Kilian.Api.Stock;
using Kilian.Api.StockLocations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Inventory;

public sealed class InventoryRunConfiguration : IEntityTypeConfiguration<InventoryRun>
{
    public void Configure(EntityTypeBuilder<InventoryRun> run)
    {
        run.ToTable("InventoryRuns", table => table.HasCheckConstraint(
            "CK_InventoryRuns_BookedHasMovement",
            "([Status] = 3 AND [MovementId] IS NOT NULL AND [BookedAt] IS NOT NULL) OR ([Status] <> 3 AND [MovementId] IS NULL AND [BookedAt] IS NULL)"));
        run.HasKey(r => r.Id);
        run.Property(r => r.Id).ValueGeneratedNever();
        run.Property(r => r.InventoryDate).HasColumnType("date");
        run.Property(r => r.Status).HasConversion<byte>().HasColumnType("tinyint");
        run.Property(r => r.CreatedById).HasMaxLength(InventoryRun.CreatedByIdMaxLength).IsRequired();
        run.Property(r => r.CreatedByName).HasMaxLength(InventoryRun.CreatedByNameMaxLength).IsRequired();
        run.Property(r => r.LastChangedById).HasMaxLength(InventoryRun.CreatedByIdMaxLength).IsRequired();
        run.Property(r => r.LastChangedByName).HasMaxLength(InventoryRun.CreatedByNameMaxLength).IsRequired();
        run.Property(r => r.BookedByName).HasMaxLength(InventoryRun.CreatedByNameMaxLength);
        run.Property(r => r.RowVersion).IsRowVersion();
        run.HasIndex(r => r.LocationId).IsUnique().HasFilter("[Status] <> 3").HasDatabaseName("UX_InventoryRuns_OneUnbookedPerLocation");
        run.HasIndex(r => new { r.Status, r.InventoryDate }).IsDescending(false, true);
        run.HasIndex(r => new { r.LocationId, r.Status, r.InventoryDate }).IsDescending(false, false, true);
        run.HasOne<StockLocation>().WithMany().HasForeignKey(r => r.LocationId).OnDelete(DeleteBehavior.NoAction);
        run.HasOne<StockMovement>().WithMany().HasForeignKey(r => r.MovementId).OnDelete(DeleteBehavior.NoAction);
    }
}
