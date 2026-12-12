using Kilian.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Vendors;

public sealed class VendorConfiguration : IEntityTypeConfiguration<Vendor>
{
    public void Configure(EntityTypeBuilder<Vendor> vendor)
    {
        vendor.ToTable("Vendors");
        vendor.HasKey(v => v.Id);
        vendor.Property(v => v.Id).ValueGeneratedNever();
        vendor.Property(v => v.Name).HasMaxLength(Vendor.NameMaxLength).UseCollation(KilianDbContext.NameCollation).IsRequired();
        vendor.Property(v => v.CalculationFactor).HasPrecision(3, 2);
        vendor.Property(v => v.RowVersion).IsRowVersion();
        vendor.HasIndex(v => v.Name).IsUnique();
    }
}
