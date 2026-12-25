using Kilian.Api.Fiscal;
using Kilian.Api.Pos;
using Kilian.Api.Registers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Company;

public sealed class CompanyProfileVersionConfiguration : IEntityTypeConfiguration<CompanyProfileVersion>
{
    public void Configure(EntityTypeBuilder<CompanyProfileVersion> version)
    {
        version.ToTable("CompanyProfileVersions", table => table.HasCheckConstraint("CK_CompanyProfileVersions_Logo", FiscalModel.LogoCheck));
        version.HasKey(v => v.Id);
        version.Property(v => v.Id).ValueGeneratedNever();
        version.Property(v => v.Name).HasMaxLength(100).IsRequired();
        version.Property(v => v.Street).HasMaxLength(100).IsRequired();
        version.Property(v => v.PostalCode).HasMaxLength(10).IsRequired();
        version.Property(v => v.Town).HasMaxLength(100).IsRequired();
        version.Property(v => v.Country).HasMaxLength(60).IsRequired();
        version.Property(v => v.VatId).HasMaxLength(20);
        version.Property(v => v.Phone).HasMaxLength(100);
        version.Property(v => v.Email).HasMaxLength(100);
        version.Property(v => v.Website).HasMaxLength(100);
        version.Property(v => v.HeaderText).HasMaxLength(200);
        version.Property(v => v.FooterText).HasMaxLength(200);
        version.Property(v => v.LogoPbm).HasColumnType("varbinary(max)");
        version.Property(v => v.LogoWidth).HasColumnType("smallint");
        version.Property(v => v.LogoHeight).HasColumnType("smallint");
        version.Property(v => v.CreatedByName).HasMaxLength(FiscalModel.StampNameMaxLength).IsRequired();
    }
}
