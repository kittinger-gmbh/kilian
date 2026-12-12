using Kilian.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.MovementReasons;

public sealed class MovementReasonConfiguration : IEntityTypeConfiguration<MovementReason>
{
    public void Configure(EntityTypeBuilder<MovementReason> reason)
    {
        reason.ToTable("MovementReasons");
        reason.HasKey(r => r.Id);
        reason.Property(r => r.Id).ValueGeneratedNever();
        reason.Property(r => r.Name).HasMaxLength(MovementReason.NameMaxLength).UseCollation(KilianDbContext.NameCollation).IsRequired();
        reason.Property(r => r.FixedKind).HasConversion<byte?>().HasColumnType("tinyint");
        reason.Property(r => r.CorrectionDirection).HasConversion<byte>().HasColumnType("tinyint").HasDefaultValue(CorrectionDirection.Both);
        reason.Property(r => r.RowVersion).IsRowVersion();
        reason.HasIndex(r => r.Name).IsUnique();
        reason.HasIndex(r => r.FixedKind).IsUnique().HasFilter("[FixedKind] IS NOT NULL");
        reason.HasData(
            new { Id = MovementReason.PurchaseId, Name = "Einkauf", IsActive = true, FixedKind = (MovementReasonKind?)MovementReasonKind.Purchase, CorrectionDirection = CorrectionDirection.Both },
            new { Id = MovementReason.SaleId, Name = "Verkauf", IsActive = true, FixedKind = (MovementReasonKind?)MovementReasonKind.Sale, CorrectionDirection = CorrectionDirection.Both },
            new { Id = MovementReason.TransferId, Name = "Umlagerung", IsActive = true, FixedKind = (MovementReasonKind?)MovementReasonKind.Transfer, CorrectionDirection = CorrectionDirection.Both },
            new { Id = MovementReason.ReversalId, Name = "Storno", IsActive = true, FixedKind = (MovementReasonKind?)MovementReasonKind.Reversal, CorrectionDirection = CorrectionDirection.Both },
            new { Id = MovementReason.InventoryId, Name = "Inventur", IsActive = true, FixedKind = (MovementReasonKind?)MovementReasonKind.Inventory, CorrectionDirection = CorrectionDirection.Both });
    }
}
