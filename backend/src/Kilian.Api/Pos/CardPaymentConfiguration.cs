using Kilian.Api.CardTerminals;
using Kilian.Api.History;
using Kilian.Api.Registers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Pos;

public sealed class CardPaymentConfiguration : IEntityTypeConfiguration<CardPayment>
{
    public void Configure(EntityTypeBuilder<CardPayment> payment)
    {
        payment.ToTable("CardPayments", table =>
        {
            table.HasCheckConstraint("CK_CardPayments_Status", "[Status] BETWEEN 1 AND 9");
            table.HasCheckConstraint("CK_CardPayments_CardLast4", "[CardLast4] IS NULL OR [CardLast4] NOT LIKE '%[^0-9]%'");
            table.HasCheckConstraint("CK_CardPayments_Progress", "[Progress] IS NULL OR [Progress] BETWEEN 1 AND 4");
            table.HasCheckConstraint("CK_CardPayments_Amounts", "[Total] > 0 AND [CashPart] >= 0 AND [CashPart] < [Total] AND [Amount] = [Total] - [CashPart] AND [Amount] > 0");
        });
        payment.HasKey(p => p.Id);
        payment.Property(p => p.Id).ValueGeneratedNever();
        payment.Property(p => p.TerminalName).HasMaxLength(CardPayment.TerminalNameMaxLength).IsRequired();
        payment.Property(p => p.SaleRequest).HasColumnType("nvarchar(max)").IsRequired();
        payment.Property(p => p.Total).HasPrecision(9, 2);
        payment.Property(p => p.CashPart).HasPrecision(9, 2);
        payment.Property(p => p.Amount).HasPrecision(9, 2);
        payment.Property(p => p.Status).HasConversion<byte>().HasColumnType("tinyint");
        payment.Property(p => p.Progress).HasConversion<byte?>().HasColumnType("tinyint");
        payment.Property(p => p.CheckoutId).HasColumnType("varchar(64)");
        payment.Property(p => p.ClientTransactionId).HasColumnType("varchar(64)");
        payment.Property(p => p.SumUpTransactionId).HasColumnType("varchar(64)");
        payment.Property(p => p.TransactionCode).HasColumnType("varchar(32)");
        payment.Property(p => p.CardType).HasColumnType("varchar(20)");
        payment.Property(p => p.CardLast4).HasColumnType("char(4)").IsFixedLength();
        payment.Property(p => p.FailureCode).HasColumnType("varchar(30)");
        payment.Property(p => p.StartedByName).HasMaxLength(HistoryEntry.ActorNameMaxLength).IsRequired();
        payment.Property(p => p.ResolvedByName).HasMaxLength(HistoryEntry.ActorNameMaxLength);
        payment.HasIndex(p => p.SaleId).IsUnique().HasDatabaseName("UX_CardPayments_SaleId");
        // One active payment (starting, running, timingOut, unclear) per register and per terminal (research R9).
        payment.HasIndex(p => p.RegisterId).IsUnique().HasFilter("[Status] IN (1, 2, 3, 4)").HasDatabaseName("UX_CardPayments_ActivePerRegister");
        payment.HasIndex(p => p.TerminalId).IsUnique().HasFilter("[Status] IN (1, 2, 3, 4)").HasDatabaseName("UX_CardPayments_ActivePerTerminal");
        payment.HasIndex(p => new { p.Status, p.Deadline }).HasDatabaseName("IX_CardPayments_Status_Deadline");
        payment.HasOne<Register>().WithMany().HasForeignKey(p => p.RegisterId).OnDelete(DeleteBehavior.NoAction);
        payment.HasOne<CardTerminal>().WithMany().HasForeignKey(p => p.TerminalId).OnDelete(DeleteBehavior.SetNull);
        payment.HasOne<RegisterDay>().WithMany().HasForeignKey(p => p.DayId).OnDelete(DeleteBehavior.NoAction);
    }
}
