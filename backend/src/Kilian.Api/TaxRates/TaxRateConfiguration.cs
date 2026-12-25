using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.TaxRates;

public sealed class TaxRateConfiguration : IEntityTypeConfiguration<TaxRate>
{
    public void Configure(EntityTypeBuilder<TaxRate> rate)
    {
        rate.ToTable("TaxRates", table =>
        {
            table.HasCheckConstraint("CK_TaxRates_Percentage", "[Percentage] >= 0 AND [Percentage] <= 100");
            table.HasCheckConstraint("CK_TaxRates_RksvCategory", "[RksvCategory] IS NULL OR [RksvCategory] BETWEEN 1 AND 5");
        });
        rate.HasKey(r => r.Id);
        rate.Property(r => r.Id).ValueGeneratedNever();
        rate.Property(r => r.Percentage).HasPrecision(5, 2);
        rate.Property(r => r.RksvCategory).HasConversion<byte?>().HasColumnType("tinyint");
        rate.Property(r => r.RowVersion).IsRowVersion();
        rate.HasIndex(r => r.Percentage).IsUnique();
    }
}
