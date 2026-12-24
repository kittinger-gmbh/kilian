using Kilian.Api.Company;
using Kilian.Api.Pos;
using Kilian.Api.Registers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Fiscal;

public sealed class FiscalReceiptConfiguration : IEntityTypeConfiguration<FiscalReceipt>
{
    public void Configure(EntityTypeBuilder<FiscalReceipt> receipt)
    {
        receipt.ToTable("FiscalReceipts", table =>
        {
            table.HasCheckConstraint("CK_FiscalReceipts_Status", "[Status] BETWEEN 0 AND 3");
            table.HasCheckConstraint("CK_FiscalReceipts_Identification", "[Status] = 0 OR [ReceiptIdentification] IS NOT NULL");
            table.HasCheckConstraint("CK_FiscalReceipts_Checked", FiscalModel.StampCheck("Checked"));
        });
        receipt.HasKey(r => r.TransactionId);
        receipt.Property(r => r.TransactionId).ValueGeneratedNever();
        receipt.Property(r => r.RegisterName).HasMaxLength(Register.NameMaxLength).IsRequired();
        receipt.Property(r => r.Status).HasConversion<byte>().HasColumnType("tinyint");
        receipt.Property(r => r.ReceiptIdentification).HasMaxLength(FiscalReceipt.IdentificationMaxLength);
        receipt.Property(r => r.CashBoxIdentification).HasMaxLength(Register.CashBoxIdentificationMaxLength);
        receipt.Property(r => r.QrData).HasMaxLength(1000);
        receipt.Property(r => r.SignatureCaption).HasMaxLength(100);
        receipt.Property(r => r.CheckedByName).HasMaxLength(FiscalModel.StampNameMaxLength);
        receipt.HasIndex(r => new { r.QueueId, r.Status, r.Number }).HasFilter("[Status] = 0").HasDatabaseName("IX_FiscalReceipts_Pending");
        receipt.HasIndex(r => new { r.RegisterId, r.Number });
        receipt.HasIndex(r => r.CompanyProfileVersionId);
        receipt.HasIndex(r => r.OutageId);
        receipt.HasOne<RegisterTransaction>().WithOne().HasForeignKey<FiscalReceipt>(r => r.TransactionId).OnDelete(DeleteBehavior.NoAction);
        receipt.HasOne<CompanyProfileVersion>().WithMany().HasForeignKey(r => r.CompanyProfileVersionId).OnDelete(DeleteBehavior.NoAction);
        receipt.HasOne<FiscalOutage>().WithMany().HasForeignKey(r => r.OutageId).OnDelete(DeleteBehavior.NoAction);
    }
}
