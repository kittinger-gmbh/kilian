using Kilian.Api.Company;
using Kilian.Api.Pos;
using Kilian.Api.Registers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Fiscal;

public sealed class FiscalRequestConfiguration : IEntityTypeConfiguration<FiscalRequest>
{
    public void Configure(EntityTypeBuilder<FiscalRequest> request)
    {
        request.ToTable("FiscalRequests", table => table.HasCheckConstraint("CK_FiscalRequests_Mode", "[Mode] BETWEEN 1 AND 3"));
        request.HasKey(r => r.OperationId);
        request.Property(r => r.OperationId).ValueGeneratedNever();
        request.Property(r => r.Mode).HasConversion<byte>().HasColumnType("tinyint");
        request.Property(r => r.BodyHash).HasColumnType("binary(32)");
        request.Property(r => r.HttpStatus).HasColumnType("smallint");
        request.HasIndex(r => r.TransactionId);
        request.HasOne<FiscalReceipt>().WithMany().HasForeignKey(r => r.TransactionId).OnDelete(DeleteBehavior.NoAction);
    }
}
