using Kilian.Api.History;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Printers;

public sealed class PrinterCommandConfiguration : IEntityTypeConfiguration<PrinterCommand>
{
    public void Configure(EntityTypeBuilder<PrinterCommand> command)
    {
        command.ToTable("PrinterCommands", table =>
        {
            table.HasCheckConstraint("CK_PrinterCommands_Command", "[Command] = 0");
            table.HasCheckConstraint("CK_PrinterCommands_Status", "[Status] BETWEEN 0 AND 3");
        });
        command.HasKey(c => c.Id);
        command.Property(c => c.Id).ValueGeneratedNever();
        command.Property(c => c.Command).HasConversion<byte>();
        command.Property(c => c.ActorId).HasMaxLength(HistoryEntry.ActorIdMaxLength).IsRequired();
        command.Property(c => c.Status).HasConversion<byte>();
        command.HasIndex(c => c.CreatedAt).HasDatabaseName("IX_PrinterCommands_CreatedAt");
    }
}
