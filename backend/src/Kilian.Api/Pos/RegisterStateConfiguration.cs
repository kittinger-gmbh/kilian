using Kilian.Api.Registers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Pos;

public sealed class RegisterStateConfiguration : IEntityTypeConfiguration<RegisterState>
{
    public void Configure(EntityTypeBuilder<RegisterState> state)
    {
        state.ToTable("RegisterStates", table => table.HasCheckConstraint("CK_RegisterStates_Balance", "[Balance] >= 0"));
        state.HasKey(s => s.RegisterId);
        state.Property(s => s.RegisterId).ValueGeneratedNever();
        state.Property(s => s.Balance).HasPrecision(9, 2);
        state.Property(s => s.TurnoverTotal).HasPrecision(11, 2);
        state.HasOne<Register>().WithOne().HasForeignKey<RegisterState>(s => s.RegisterId).OnDelete(DeleteBehavior.Cascade);
        state.HasOne<RegisterDay>().WithMany().HasForeignKey(s => s.OpenDayId).OnDelete(DeleteBehavior.NoAction);
    }
}
