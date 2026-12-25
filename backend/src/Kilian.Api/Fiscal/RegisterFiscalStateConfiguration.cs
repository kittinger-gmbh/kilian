using Kilian.Api.Company;
using Kilian.Api.Pos;
using Kilian.Api.Registers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Fiscal;

public sealed class RegisterFiscalStateConfiguration : IEntityTypeConfiguration<RegisterFiscalState>
{
    public void Configure(EntityTypeBuilder<RegisterFiscalState> state)
    {
        state.ToTable("RegisterFiscalStates", table => table.HasCheckConstraint("CK_RegisterFiscalStates_Status", "[Status] BETWEEN 0 AND 3"));
        state.HasKey(s => s.RegisterId);
        state.Property(s => s.RegisterId).ValueGeneratedNever();
        state.Property(s => s.Status).HasConversion<byte>().HasColumnType("tinyint");
        state.Property(s => s.LastPeriodReceiptMonth).HasColumnType("date");
        state.Property(s => s.CertificateSerial).HasMaxLength(100);
        state.HasIndex(s => s.OpenOutageId);
        state.HasOne<Register>().WithOne().HasForeignKey<RegisterFiscalState>(s => s.RegisterId).OnDelete(DeleteBehavior.Cascade);
        state.HasOne<FiscalOutage>().WithMany().HasForeignKey(s => s.OpenOutageId).OnDelete(DeleteBehavior.NoAction);
    }
}
