using Kilian.Api.Company;
using Kilian.Api.Fiscal;
using Kilian.Api.Pos;
using Kilian.Api.Registers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Receipts;

public sealed class ReceiptPrintConfiguration : IEntityTypeConfiguration<ReceiptPrint>
{
    public void Configure(EntityTypeBuilder<ReceiptPrint> print)
    {
        print.ToTable("ReceiptPrints", table =>
        {
            table.HasCheckConstraint("CK_ReceiptPrints_Variant", "[Variant] BETWEEN 1 AND 4");
            table.HasCheckConstraint("CK_ReceiptPrints_Outcome", "[Outcome] BETWEEN 0 AND 4");
            table.HasCheckConstraint("CK_ReceiptPrints_Requested", FiscalModel.StampCheck("Requested"));
        });
        print.HasKey(p => p.Id);
        print.Property(p => p.Id).ValueGeneratedNever();
        print.Property(p => p.Variant).HasConversion<byte>().HasColumnType("tinyint");
        print.Property(p => p.PrinterName).HasMaxLength(ReceiptPrint.PrinterNameMaxLength).IsRequired();
        print.Property(p => p.RequestedByName).HasMaxLength(FiscalModel.StampNameMaxLength);
        print.Property(p => p.Automatic).HasDefaultValueSql("0").HasSentinel(false);
        print.Property(p => p.Outcome).HasConversion<byte>().HasColumnType("tinyint");
        print.Property(p => p.Reason).HasMaxLength(ReceiptPrint.ReasonMaxLength);
        print.HasIndex(p => p.TransactionId);
        // The queue of prints waiting for a printer (outcome Queued) is read oldest first.
        print.HasIndex(p => p.RequestedAt).HasFilter("[Outcome] = 4").HasDatabaseName("IX_ReceiptPrints_Queued");
        // Deliberately no foreign key on PrinterId: the record stays 7 years, a printer may be deleted (feature 011).
        print.HasOne<RegisterTransaction>().WithMany().HasForeignKey(p => p.TransactionId).OnDelete(DeleteBehavior.NoAction);
    }
}
