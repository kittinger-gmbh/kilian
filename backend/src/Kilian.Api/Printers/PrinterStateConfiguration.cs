using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Printers;

public sealed class PrinterStateConfiguration : IEntityTypeConfiguration<PrinterState>
{
    public void Configure(EntityTypeBuilder<PrinterState> state)
    {
        state.ToTable("PrinterStates", table => table.HasCheckConstraint("CK_PrinterStates_Status", "[Status] IS NULL OR [Status] BETWEEN 0 AND 4"));
        state.HasKey(s => s.PrinterId);
        state.Property(s => s.PrinterId).ValueGeneratedNever();
        state.Property(s => s.Status).HasConversion<byte?>();
        state.Property(s => s.Message).HasMaxLength(PrinterState.MessageMaxLength);
        state.Property(s => s.Queue).HasDefaultValue("[]").IsRequired();
        state.Property(s => s.QueueMore).HasDefaultValue(0);
        state.HasOne<Printer>().WithOne().HasForeignKey<PrinterState>(s => s.PrinterId).OnDelete(DeleteBehavior.Cascade);
    }
}
