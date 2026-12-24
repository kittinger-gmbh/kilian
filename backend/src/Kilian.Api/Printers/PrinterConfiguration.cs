using Kilian.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Printers;

public sealed class PrinterConfiguration : IEntityTypeConfiguration<Printer>
{
    public void Configure(EntityTypeBuilder<Printer> printer)
    {
        // Selectable printers (feature 011, data-model.md). No foreign key from the operational tables to Printers.
        printer.ToTable("Printers", table => table.HasCheckConstraint("CK_Printers_DefaultIsLabel", "[IsDefault] = 0 OR [Model] = 0"));
        printer.HasKey(p => p.Id);
        printer.Property(p => p.Id).ValueGeneratedNever();
        printer.Property(p => p.Name).HasMaxLength(Printer.NameMaxLength).UseCollation(KilianDbContext.NameCollation).IsRequired();
        printer.Property<string>("NameKey").HasMaxLength(Printer.NameMaxLength).HasComputedColumnSql("UPPER([Name])", stored: true).IsRequired();
        printer.Property(p => p.Model).HasConversion<byte>();
        printer.Property(p => p.CertificateDer).HasColumnType("varbinary(4096)");
        printer.Property(p => p.CertificateThumbprint).HasColumnType("char(40)");
        printer.Property(p => p.RowVersion).IsRowVersion();
        printer.HasIndex("NameKey").IsUnique().HasDatabaseName("UX_Printers_NameKey");
        printer.HasIndex(p => p.IsDefault).IsUnique().HasFilter("[IsDefault] = 1").HasDatabaseName("UX_Printers_Default");
        printer.HasIndex(p => p.CertificateThumbprint).IsUnique().HasFilter("[CertificateThumbprint] IS NOT NULL").HasDatabaseName("UX_Printers_CertificateThumbprint");
    }
}
