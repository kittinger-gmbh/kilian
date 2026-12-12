using Kilian.Api.History;
using Kilian.Api.Inventory;
using Kilian.Api.MovementReasons;
using Kilian.Api.StockLocations;
using Kilian.Api.Vendors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Stock;

public sealed class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> movement)
    {
        movement.ToTable("StockMovements", table =>
        {
            table.HasCheckConstraint("CK_StockMovements_DeliveryNoLocations", "[Type] <> 1 OR ([SourceLocationId] IS NULL AND [DestinationLocationId] IS NULL)");
            table.HasCheckConstraint("CK_StockMovements_TransferNoVendor", "[Type] <> 2 OR [VendorId] IS NULL");
            table.HasCheckConstraint("CK_StockMovements_CorrectionNoVendorNoLocations", "[Type] <> 3 OR ([VendorId] IS NULL AND [SourceLocationId] IS NULL AND [DestinationLocationId] IS NULL)");
            table.HasCheckConstraint("CK_StockMovements_FinalizedHasDate", "[Status] <> 2 OR [FinalizedAt] IS NOT NULL");
            table.HasCheckConstraint("CK_StockMovements_FinalizedHasEffectiveAt", "[Status] <> 2 OR [EffectiveAt] IS NOT NULL");
        });
        movement.HasKey(m => m.Id);
        movement.Property(m => m.Id).ValueGeneratedNever();
        movement.Property(m => m.Type).HasConversion<byte>();
        movement.Property(m => m.Status).HasConversion<byte>();
        movement.Property(m => m.CreatedById).HasMaxLength(HistoryEntry.ActorIdMaxLength).IsRequired();
        movement.Property(m => m.CreatedByName).HasMaxLength(HistoryEntry.ActorNameMaxLength).IsRequired();
        movement.Property(m => m.LastChangedById).HasMaxLength(HistoryEntry.ActorIdMaxLength).IsRequired();
        movement.Property(m => m.LastChangedByName).HasMaxLength(HistoryEntry.ActorNameMaxLength).IsRequired();
        movement.Property(m => m.FinalizedByName).HasMaxLength(HistoryEntry.ActorNameMaxLength);
        movement.Property(m => m.RowVersion).IsRowVersion();
        movement.HasIndex(m => m.RevertsMovementId).IsUnique().HasFilter("[RevertsMovementId] IS NOT NULL");
        // The list's order, covering the header filters: count, filter and page ids never touch the clustered table (Azure SQL Basic, 5 DTU).
        movement.HasIndex(m => new { m.Status, m.EffectiveAt, m.Id }).IsDescending(false, true, true)
            .IncludeProperties(m => new { m.Type, m.ReasonId, m.VendorId, m.SourceLocationId, m.DestinationLocationId });
        movement.HasIndex(m => m.InventoryRunId).IsUnique().HasFilter("[InventoryRunId] IS NOT NULL");
        movement.HasIndex(m => new { m.Status, m.LastChangedAt }).IsDescending(false, true);
        movement.HasIndex(m => m.VendorId);
        movement.HasIndex(m => m.ReasonId);
        movement.HasIndex(m => m.SourceLocationId);
        movement.HasIndex(m => m.DestinationLocationId);
        movement.HasOne<MovementReason>().WithMany().HasForeignKey(m => m.ReasonId).OnDelete(DeleteBehavior.NoAction);
        movement.HasOne<Vendor>().WithMany().HasForeignKey(m => m.VendorId).OnDelete(DeleteBehavior.NoAction);
        movement.HasOne<StockLocation>().WithMany().HasForeignKey(m => m.SourceLocationId).OnDelete(DeleteBehavior.NoAction);
        movement.HasOne<StockLocation>().WithMany().HasForeignKey(m => m.DestinationLocationId).OnDelete(DeleteBehavior.NoAction);
        movement.HasOne<StockMovement>().WithMany().HasForeignKey(m => m.RevertsMovementId).OnDelete(DeleteBehavior.NoAction);
        movement.HasOne<InventoryRun>().WithMany().HasForeignKey(m => m.InventoryRunId).OnDelete(DeleteBehavior.NoAction);
    }
}
