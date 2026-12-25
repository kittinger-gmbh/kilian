using Kilian.Api.Company;
using Kilian.Api.Pos;
using Kilian.Api.Registers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Fiscal;

public sealed class FiscalOutageConfiguration : IEntityTypeConfiguration<FiscalOutage>
{
    public void Configure(EntityTypeBuilder<FiscalOutage> outage)
    {
        outage.ToTable("FiscalOutages", table =>
        {
            table.HasCheckConstraint("CK_FiscalOutages_Kind", "[Kind] BETWEEN 1 AND 2");
            table.HasCheckConstraint("CK_FiscalOutages_Reported", FiscalModel.StampCheck("Reported"));
        });
        outage.HasKey(o => o.Id);
        outage.Property(o => o.Id).ValueGeneratedNever();
        outage.Property(o => o.Kind).HasConversion<byte>().HasColumnType("tinyint");
        outage.Property(o => o.Cause).HasMaxLength(FiscalOutage.CauseMaxLength);
        outage.Property(o => o.ReportedByName).HasMaxLength(FiscalModel.StampNameMaxLength);
        outage.HasIndex(o => o.RegisterId).IsUnique().HasFilter("[EndedAt] IS NULL").HasDatabaseName("UX_FiscalOutages_OpenPerRegister");
        outage.HasIndex(o => o.EndedByTransactionId);
        outage.HasOne<Register>().WithMany().HasForeignKey(o => o.RegisterId).OnDelete(DeleteBehavior.NoAction);
        outage.HasOne<RegisterTransaction>().WithMany().HasForeignKey(o => o.EndedByTransactionId).OnDelete(DeleteBehavior.NoAction);
    }
}
