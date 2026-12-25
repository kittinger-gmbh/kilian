using Kilian.Api.Company;
using Kilian.Api.Pos;
using Kilian.Api.Registers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Fiscal;

public sealed class FiscalExportConfiguration : IEntityTypeConfiguration<FiscalExport>
{
    public void Configure(EntityTypeBuilder<FiscalExport> export)
    {
        export.ToTable("FiscalExports", table =>
        {
            table.HasCheckConstraint("CK_FiscalExports_Status", "[Status] BETWEEN 0 AND 3");
            table.HasCheckConstraint("CK_FiscalExports_Range", "[From] <= [To] AND DATEDIFF(DAY, [From], [To]) < 400");
            table.HasCheckConstraint("CK_FiscalExports_Requested", FiscalModel.StampCheck("Requested"));
        });
        export.HasKey(e => e.Id);
        export.Property(e => e.Id).ValueGeneratedNever();
        export.Property(e => e.From).HasColumnType("date");
        export.Property(e => e.To).HasColumnType("date");
        export.Property(e => e.Status).HasConversion<byte>().HasColumnType("tinyint");
        export.Property(e => e.RequestedByName).HasMaxLength(FiscalModel.StampNameMaxLength);
        export.Property(e => e.Content).HasColumnType("varbinary(max)");
        export.Property(e => e.FailureReason).HasMaxLength(FiscalExport.FailureReasonMaxLength);
        export.HasIndex(e => new { e.RegisterId, e.To });
        export.HasOne<Register>().WithMany().HasForeignKey(e => e.RegisterId).OnDelete(DeleteBehavior.NoAction);
    }
}
