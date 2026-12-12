using Kilian.Api.TaxRates;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Pos;

public sealed class RegisterSaleTaxTotalConfiguration : IEntityTypeConfiguration<RegisterSaleTaxTotal>
{
    public void Configure(EntityTypeBuilder<RegisterSaleTaxTotal> total)
    {
        total.ToTable("RegisterSaleTaxTotals");
        total.HasKey(t => new { t.TransactionId, t.TaxRateId });
        total.Property(t => t.TaxRate).HasPrecision(5, 2);
        total.Property(t => t.Gross).HasPrecision(9, 2);
        total.Property(t => t.Net).HasPrecision(9, 2);
        total.Property(t => t.Tax).HasPrecision(9, 2);
        total.HasIndex(t => t.TaxRateId);
        total.HasOne<RegisterTransaction>().WithMany().HasForeignKey(t => t.TransactionId).OnDelete(DeleteBehavior.NoAction);
        total.HasOne<TaxRate>().WithMany().HasForeignKey(t => t.TaxRateId).OnDelete(DeleteBehavior.NoAction);
    }
}
