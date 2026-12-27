using Kilian.Api.Articles;
using Kilian.Api.ProceedsAccounts;
using Kilian.Api.TaxRates;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Pos;

public sealed class RegisterSaleLineConfiguration : IEntityTypeConfiguration<RegisterSaleLine>
{
    public void Configure(EntityTypeBuilder<RegisterSaleLine> line)
    {
        line.ToTable("RegisterSaleLines", table =>
        {
            table.HasCheckConstraint("CK_RegisterSaleLines_Count", "[Count] <> 0");
            table.HasCheckConstraint(
                "CK_RegisterSaleLines_TaxRate",
                "([TaxRate] IS NULL AND [TaxRateId] IS NULL) OR ([TaxRate] IS NOT NULL AND [TaxRateId] IS NOT NULL)");
            // Feature 015. No "Source = 0 <=> LineDiscount = 0": a percentage that rounds to 0.00 and an explicit removal are Source 1 with 0.
            table.HasCheckConstraint("CK_RegisterSaleLines_DiscountSource", "[LineDiscountSource] BETWEEN 0 AND 2");
            table.HasCheckConstraint("CK_RegisterSaleLines_NoDiscount", "[LineDiscountSource] <> 0 OR ([LineDiscount] = 0 AND [LineDiscountPercent] IS NULL)");
            table.HasCheckConstraint("CK_RegisterSaleLines_CustomerPercent", "[LineDiscountSource] <> 2 OR [LineDiscountPercent] IS NOT NULL");
        });
        line.HasKey(l => new { l.TransactionId, l.Position });
        line.Property(l => l.ArticleName).HasMaxLength(200).IsRequired();
        line.Property(l => l.Ean).HasColumnType("char(13)");
        line.Property(l => l.Count).HasPrecision(5, 1);
        line.Property(l => l.UnitPrice).HasPrecision(9, 2);
        line.Property(l => l.LineDiscount).HasPrecision(9, 2);
        line.Property(l => l.DistributedDiscount).HasPrecision(9, 2);
        line.Property(l => l.LineTotal).HasPrecision(9, 2);
        line.Property(l => l.TaxRate).HasPrecision(5, 2);
        line.Property(l => l.LineDiscountPercent).HasPrecision(5, 2);
        line.Property(l => l.LineDiscountSource).HasConversion<byte>().HasDefaultValue(LineDiscountSource.None);
        line.Property(l => l.CustomerDiscountEligible).HasDefaultValue(true);
        line.HasIndex(l => l.ArticleId);
        line.HasIndex(l => l.TaxRateId);
        line.HasIndex(l => l.AccountId);
        line.HasOne<RegisterTransaction>().WithMany().HasForeignKey(l => l.TransactionId).OnDelete(DeleteBehavior.NoAction);
        line.HasOne<Article>().WithMany().HasForeignKey(l => l.ArticleId).OnDelete(DeleteBehavior.NoAction);
        line.HasOne<TaxRate>().WithMany().HasForeignKey(l => l.TaxRateId).OnDelete(DeleteBehavior.NoAction);
        line.HasOne<ProceedsAccount>().WithMany().HasForeignKey(l => l.AccountId).OnDelete(DeleteBehavior.NoAction);
    }
}
