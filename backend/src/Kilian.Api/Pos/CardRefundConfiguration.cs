using Kilian.Api.History;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Pos;

public sealed class CardRefundConfiguration : IEntityTypeConfiguration<CardRefund>
{
    public void Configure(EntityTypeBuilder<CardRefund> refund)
    {
        refund.ToTable("CardRefunds", table =>
        {
            table.HasCheckConstraint("CK_CardRefunds_Status", "[Status] BETWEEN 1 AND 3");
            table.HasCheckConstraint("CK_CardRefunds_Amount", "[Amount] > 0");
        });
        refund.HasKey(r => r.Id);
        refund.Property(r => r.Id).ValueGeneratedNever();
        refund.Property(r => r.Amount).HasPrecision(9, 2);
        refund.Property(r => r.Status).HasConversion<byte>().HasColumnType("tinyint");
        refund.Property(r => r.FailureCode).HasColumnType("varchar(30)");
        refund.Property(r => r.RequestedByName).HasMaxLength(HistoryEntry.ActorNameMaxLength).IsRequired();
        refund.HasIndex(r => r.OriginalTransactionId).IsUnique().HasDatabaseName("UX_CardRefunds_OriginalTransactionId");
        refund.HasIndex(r => r.CardPaymentId);
        refund.HasOne<RegisterTransaction>().WithMany().HasForeignKey(r => r.OriginalTransactionId).OnDelete(DeleteBehavior.NoAction);
        refund.HasOne<CardPayment>().WithMany().HasForeignKey(r => r.CardPaymentId).OnDelete(DeleteBehavior.NoAction);
    }
}
