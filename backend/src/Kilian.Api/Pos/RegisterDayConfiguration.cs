using Kilian.Api.Registers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Pos;

public sealed class RegisterDayConfiguration : IEntityTypeConfiguration<RegisterDay>
{
    public void Configure(EntityTypeBuilder<RegisterDay> day)
    {
        day.ToTable("RegisterDays");
        day.HasKey(d => d.Id);
        day.Property(d => d.Id).ValueGeneratedNever();
        day.Property(d => d.Date).HasColumnType("date");
        day.Property(d => d.OpeningBalance).HasPrecision(9, 2);
        day.Property(d => d.Status).HasConversion<byte>();
        day.HasIndex(d => new { d.RegisterId, d.Date }).IsUnique();
        day.HasOne<Register>().WithMany().HasForeignKey(d => d.RegisterId).OnDelete(DeleteBehavior.NoAction);
    }
}
