using Kilian.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.CardTerminals;

public sealed class CardTerminalConfiguration : IEntityTypeConfiguration<CardTerminal>
{
    public void Configure(EntityTypeBuilder<CardTerminal> terminal)
    {
        // Card payments with SumUp Solo (feature 013, data-model.md).
        terminal.ToTable("CardTerminals", table => table.HasCheckConstraint(
            "CK_CardTerminals_MenuLockSupport", "[MenuLockSupport] IN ('supported', 'unsupported', 'unknown')"));
        terminal.HasKey(t => t.Id);
        terminal.Property(t => t.Id).ValueGeneratedNever();
        terminal.Property(t => t.Name).HasMaxLength(CardTerminal.NameMaxLength).UseCollation(KilianDbContext.NameCollation).IsRequired();
        terminal.Property<string>("NameKey").HasMaxLength(CardTerminal.NameMaxLength).HasComputedColumnSql("UPPER([Name])", stored: true).IsRequired();
        terminal.Property(t => t.ReaderId).HasColumnType("varchar(40)").IsRequired();
        terminal.Property(t => t.DeviceIdentifier).HasColumnType("varchar(64)");
        terminal.Property(t => t.DeviceModel).HasColumnType("varchar(20)").IsRequired();
        terminal.Property(t => t.MenuLockError).HasColumnType("varchar(30)");
        terminal.Property(t => t.MenuLockSupport).HasColumnType("varchar(12)").HasDefaultValue(MenuLockSupports.Unknown).IsRequired();
        terminal.Property(t => t.PinVersion).HasColumnType("varchar(64)");
        terminal.Property(t => t.IsActive).HasDefaultValue(true);
        terminal.Property(t => t.RowVersion).IsRowVersion();
        terminal.HasIndex("NameKey").IsUnique().HasDatabaseName("UX_CardTerminals_NameKey");
        terminal.HasIndex(t => t.ReaderId).IsUnique().HasDatabaseName("UX_CardTerminals_ReaderId");
    }
}
