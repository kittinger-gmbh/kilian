using Kilian.Api.History;
using Kilian.Api.Registers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Pos;

public sealed class RegisterDayClosingConfiguration : IEntityTypeConfiguration<RegisterDayClosing>
{
    public void Configure(EntityTypeBuilder<RegisterDayClosing> closing)
    {
        closing.ToTable("RegisterDayClosings");
        closing.HasKey(c => c.Id);
        closing.Property(c => c.Id).ValueGeneratedNever();
        closing.Property(c => c.Counted).HasPrecision(9, 2);
        closing.Property(c => c.Expected).HasPrecision(9, 2);
        closing.Property(c => c.Figures).IsRequired();
        closing.Property(c => c.Denominations).HasMaxLength(RegisterDayClosing.DenominationsMaxLength);
        closing.Property(c => c.ClosedByName).HasMaxLength(HistoryEntry.ActorNameMaxLength).IsRequired();
        closing.Property(c => c.ReopenedByName).HasMaxLength(HistoryEntry.ActorNameMaxLength);
        closing.HasIndex(c => new { c.RegisterId, c.ClosedAt }).IsDescending(false, true);
        closing.HasIndex(c => c.DayId);
        closing.HasOne<RegisterDay>().WithMany().HasForeignKey(c => c.DayId).OnDelete(DeleteBehavior.NoAction);
        closing.HasOne<Register>().WithMany().HasForeignKey(c => c.RegisterId).OnDelete(DeleteBehavior.NoAction);
    }
}
