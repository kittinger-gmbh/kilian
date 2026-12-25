using Kilian.Api.Company;
using Kilian.Api.Pos;
using Kilian.Api.Registers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Fiscal;

public sealed class FiscalConnectionStateConfiguration : IEntityTypeConfiguration<FiscalConnectionState>
{
    public void Configure(EntityTypeBuilder<FiscalConnectionState> state)
    {
        state.ToTable("FiscalConnectionStates", table =>
        {
            table.HasCheckConstraint("CK_FiscalConnectionStates_Id", "[Id] = 1");
            table.HasCheckConstraint("CK_FiscalConnectionStates_Outcome", "[Outcome] IS NULL OR [Outcome] BETWEEN 0 AND 2");
        });
        state.HasKey(c => c.Id);
        state.Property(c => c.Id).HasColumnType("tinyint").ValueGeneratedNever();
        state.Property(c => c.Outcome).HasConversion<byte?>().HasColumnType("tinyint");
        state.Property(c => c.HttpStatus).HasColumnType("smallint");
        state.HasData(new FiscalConnectionState { Id = FiscalConnectionState.SingleId });
    }
}
