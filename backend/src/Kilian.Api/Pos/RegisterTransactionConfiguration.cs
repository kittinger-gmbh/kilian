using Kilian.Api.Customers;
using Kilian.Api.DiscountLevels;
using Kilian.Api.History;
using Kilian.Api.Registers;
using Kilian.Api.Stock;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Pos;

public sealed class RegisterTransactionConfiguration : IEntityTypeConfiguration<RegisterTransaction>
{
    public void Configure(EntityTypeBuilder<RegisterTransaction> transaction)
    {
        transaction.ToTable("RegisterTransactions", table =>
        {
            table.HasCheckConstraint("CK_RegisterTransactions_Kind", "[Kind] BETWEEN 1 AND 9");
            table.HasCheckConstraint(
                "CK_RegisterTransactions_Day",
                "([Kind] BETWEEN 1 AND 4 AND [DayId] IS NOT NULL) OR ([Kind] BETWEEN 5 AND 9 AND [DayId] IS NULL)");
            table.HasCheckConstraint("CK_RegisterTransactions_BalanceAfter", "[BalanceAfter] >= 0");
            table.HasCheckConstraint("CK_RegisterTransactions_Amount", "[Amount] <> 0 OR ([Kind] IN (1, 2) AND ([Total] = 0 OR [CardAmount] IS NOT NULL)) OR [Kind] BETWEEN 5 AND 9");
            table.HasCheckConstraint("CK_RegisterTransactions_AmountSign", "([Kind] <> 3 OR [Amount] > 0) AND ([Kind] <> 4 OR [Amount] < 0)");
            table.HasCheckConstraint(
                "CK_RegisterTransactions_SaleColumns",
                "([Kind] IN (1, 2) AND [Subtotal] IS NOT NULL AND [Total] IS NOT NULL AND [Total] = [Amount] + ISNULL([CardAmount], 0) AND [TurnoverAfter] IS NOT NULL AND [Reason] IS NULL) " +
                "OR ([Kind] IN (3, 4) AND [Reason] IS NOT NULL AND [Subtotal] IS NULL AND [DiscountKind] IS NULL AND [DiscountValue] IS NULL AND [DiscountAmount] IS NULL " +
                "AND [Total] IS NULL AND [PaymentMethod] IS NULL AND [Given] IS NULL AND [Change] IS NULL AND [TurnoverAfter] IS NULL " +
                "AND [CancelsTransactionId] IS NULL AND [StockMovementId] IS NULL) " +
                "OR ([Kind] BETWEEN 5 AND 9 AND [Reason] IS NULL AND [Subtotal] IS NULL AND [DiscountKind] IS NULL AND [DiscountValue] IS NULL " +
                "AND [DiscountAmount] IS NULL AND [Total] IS NULL AND [PaymentMethod] IS NULL AND [Given] IS NULL AND [Change] IS NULL " +
                "AND [TurnoverAfter] IS NULL AND [CancelsTransactionId] IS NULL AND [StockMovementId] IS NULL " +
                "AND [CardAmount] IS NULL AND [CardPaymentId] IS NULL AND [CardRefundId] IS NULL)");
            table.HasCheckConstraint(
                "CK_RegisterTransactions_Cancels",
                "([Kind] = 2 AND [CancelsTransactionId] IS NOT NULL) OR ([Kind] <> 2 AND [CancelsTransactionId] IS NULL)");
            table.HasCheckConstraint(
                "CK_RegisterTransactions_PaymentOnlyOnSales",
                "[Kind] = 1 OR ([PaymentMethod] IS NULL AND [Given] IS NULL AND [Change] IS NULL)");
            table.HasCheckConstraint("CK_RegisterTransactions_CardAmountKind", "[CardAmount] IS NULL OR [Kind] IN (1, 2)");
            table.HasCheckConstraint(
                "CK_RegisterTransactions_PaymentMethodCard",
                "[PaymentMethod] IS NULL OR ([PaymentMethod] = 1 AND [CardAmount] IS NULL) OR ([PaymentMethod] IN (2, 3) AND [CardAmount] IS NOT NULL)");
            // Feature 015: the customer snapshot is complete exactly when a customer is linked, and only sales and cancellations link one.
            table.HasCheckConstraint(
                "CK_RegisterTransactions_CustomerSnapshot",
                "([CustomerId] IS NULL AND [CustomerDiscountLevelName] IS NULL AND [CustomerDiscountPercent] IS NULL AND [CustomerDiscountAmount] IS NULL) " +
                "OR ([CustomerId] IS NOT NULL AND [CustomerDiscountPercent] IS NOT NULL AND [CustomerDiscountAmount] IS NOT NULL)");
            table.HasCheckConstraint("CK_RegisterTransactions_CustomerKind", "[CustomerId] IS NULL OR [Kind] IN (1, 2)");
        });
        transaction.HasKey(t => t.Id);
        transaction.Property(t => t.Id).ValueGeneratedNever();
        transaction.Property(t => t.Kind).HasConversion<byte>();
        transaction.Property(t => t.DiscountKind).HasConversion<byte?>().HasColumnType("tinyint");
        transaction.Property(t => t.PaymentMethod).HasConversion<byte?>().HasColumnType("tinyint");
        transaction.Property(t => t.RecordedByName).HasMaxLength(HistoryEntry.ActorNameMaxLength).IsRequired();
        transaction.Property(t => t.Reason).HasMaxLength(200);
        transaction.Property(t => t.Amount).HasPrecision(9, 2);
        transaction.Property(t => t.BalanceAfter).HasPrecision(9, 2);
        transaction.Property(t => t.Subtotal).HasPrecision(9, 2);
        transaction.Property(t => t.DiscountValue).HasPrecision(9, 2);
        transaction.Property(t => t.DiscountAmount).HasPrecision(9, 2);
        transaction.Property(t => t.Total).HasPrecision(9, 2);
        transaction.Property(t => t.CardAmount).HasPrecision(9, 2);
        transaction.Property(t => t.Given).HasPrecision(9, 2);
        transaction.Property(t => t.Change).HasPrecision(9, 2);
        transaction.Property(t => t.TurnoverAfter).HasPrecision(11, 2);
        transaction.Property(t => t.CustomerDiscountLevelName).HasMaxLength(DiscountLevel.NameMaxLength);
        transaction.Property(t => t.CustomerDiscountPercent).HasPrecision(5, 2);
        transaction.Property(t => t.CustomerDiscountAmount).HasPrecision(9, 2);
        transaction.HasIndex(t => new { t.RegisterId, t.Number }).IsUnique();
        transaction.HasIndex(t => new { t.DayId, t.Number }).IsDescending(false, true)
            .IncludeProperties(t => new { t.Kind, t.Amount, t.RecordedAt });
        transaction.HasIndex(t => t.RegisterId, "UX_RegisterTransactions_StartReceipt").IsUnique().HasFilter("[Kind] = 5");
        transaction.HasIndex(t => t.RegisterId, "UX_RegisterTransactions_StopReceipt").IsUnique().HasFilter("[Kind] = 9");
        transaction.HasIndex(t => new { t.RegisterId, t.RecordedAt }).IncludeProperties(t => new { t.Kind, t.Number });
        transaction.HasIndex(t => t.CancelsTransactionId).IsUnique().HasFilter("[CancelsTransactionId] IS NOT NULL");
        transaction.HasIndex(t => t.StockMovementId);
        transaction.HasIndex(t => t.CardPaymentId).IsUnique().HasFilter("[CardPaymentId] IS NOT NULL");
        transaction.HasIndex(t => t.CardRefundId).IsUnique().HasFilter("[CardRefundId] IS NOT NULL");
        transaction.HasIndex(t => new { t.CustomerId, t.RecordedAt }).IsDescending(false, true);
        transaction.HasOne<Register>().WithMany().HasForeignKey(t => t.RegisterId).OnDelete(DeleteBehavior.NoAction);
        transaction.HasOne<RegisterDay>().WithMany().HasForeignKey(t => t.DayId).OnDelete(DeleteBehavior.NoAction);
        transaction.HasOne<RegisterTransaction>().WithMany().HasForeignKey(t => t.CancelsTransactionId).OnDelete(DeleteBehavior.NoAction);
        transaction.HasOne<StockMovement>().WithMany().HasForeignKey(t => t.StockMovementId).OnDelete(DeleteBehavior.NoAction);
        transaction.HasOne<CardPayment>().WithMany().HasForeignKey(t => t.CardPaymentId).OnDelete(DeleteBehavior.NoAction);
        transaction.HasOne<CardRefund>().WithMany().HasForeignKey(t => t.CardRefundId).OnDelete(DeleteBehavior.NoAction);
        transaction.HasOne<Customer>().WithMany().HasForeignKey(t => t.CustomerId).OnDelete(DeleteBehavior.NoAction);
    }
}
