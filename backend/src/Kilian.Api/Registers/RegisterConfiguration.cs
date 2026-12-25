using Kilian.Api.CardTerminals;
using Kilian.Api.Data;
using Kilian.Api.Fiscal;
using Kilian.Api.Printers;
using Kilian.Api.ProceedsAccounts;
using Kilian.Api.StockLocations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Registers;

public sealed class RegisterConfiguration : IEntityTypeConfiguration<Register>
{
    public void Configure(EntityTypeBuilder<Register> register)
    {
        // Point of sale (feature 010). Every foreign key is NO ACTION except Registers -> RegisterStates (data-model.md).
        register.ToTable("Registers", table =>
        {
            table.HasCheckConstraint("CK_Registers_FonRegistered", FiscalModel.StampCheck("FonRegistered"));
            table.HasCheckConstraint("CK_Registers_FonDeregistered", FiscalModel.StampCheck("FonDeregistered"));
        });
        register.HasKey(r => r.Id);
        register.Property(r => r.Id).ValueGeneratedNever();
        register.Property(r => r.Name).HasMaxLength(Register.NameMaxLength).UseCollation(KilianDbContext.NameCollation).IsRequired();
        register.Property<string>("NameKey").HasMaxLength(Register.NameMaxLength).HasComputedColumnSql("UPPER([Name])", stored: true).IsRequired();
        register.Property(r => r.RowVersion).IsRowVersion();
        register.HasIndex("NameKey").IsUnique();
        register.HasIndex(r => r.LocationId);
        register.HasIndex(r => r.AccountId);
        register.HasIndex(r => r.CardTerminalId);
        register.HasOne<CardTerminal>().WithMany().HasForeignKey(r => r.CardTerminalId).OnDelete(DeleteBehavior.NoAction);
        register.Property(r => r.CashBoxIdentification).HasMaxLength(Register.CashBoxIdentificationMaxLength);
        register.Property(r => r.FonRegisteredByName).HasMaxLength(FiscalModel.StampNameMaxLength);
        register.Property(r => r.FonDeregisteredByName).HasMaxLength(FiscalModel.StampNameMaxLength);
        register.HasIndex(r => r.ReceiptPrinterId);
        register.HasIndex(r => r.FiscalQueueId).IsUnique().HasFilter("[FiscalQueueId] IS NOT NULL").HasDatabaseName("UX_Registers_FiscalQueueId");
        register.HasOne<Printer>().WithMany().HasForeignKey(r => r.ReceiptPrinterId).OnDelete(DeleteBehavior.NoAction);
        register.HasOne<StockLocation>().WithMany().HasForeignKey(r => r.LocationId).OnDelete(DeleteBehavior.NoAction);
        register.HasOne<ProceedsAccount>().WithMany().HasForeignKey(r => r.AccountId).OnDelete(DeleteBehavior.NoAction);
    }
}
