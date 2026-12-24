using Kilian.Api.Fiscal;
using Kilian.Api.Pos;
using Kilian.Api.Registers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Company;

public sealed class CompanyProfileConfiguration : IEntityTypeConfiguration<CompanyProfile>
{
    public void Configure(EntityTypeBuilder<CompanyProfile> profile)
    {
        profile.ToTable("CompanyProfile", table =>
        {
            table.HasCheckConstraint("CK_CompanyProfile_Id", "[Id] = 1");
            table.HasCheckConstraint("CK_CompanyProfile_Logo", FiscalModel.LogoCheck);
        });
        profile.HasKey(p => p.Id);
        profile.Property(p => p.Id).HasColumnType("tinyint").ValueGeneratedNever();
        profile.Property(p => p.Name).HasMaxLength(100).IsRequired();
        profile.Property(p => p.Street).HasMaxLength(100).IsRequired();
        profile.Property(p => p.PostalCode).HasMaxLength(10).IsRequired();
        profile.Property(p => p.Town).HasMaxLength(100).IsRequired();
        profile.Property(p => p.Country).HasMaxLength(60).IsRequired();
        profile.Property(p => p.VatId).HasMaxLength(20);
        profile.Property(p => p.Phone).HasMaxLength(100);
        profile.Property(p => p.Email).HasMaxLength(100);
        profile.Property(p => p.Website).HasMaxLength(100);
        profile.Property(p => p.HeaderText).HasMaxLength(200);
        profile.Property(p => p.FooterText).HasMaxLength(200);
        profile.Property(p => p.LogoPbm).HasColumnType("varbinary(max)");
        profile.Property(p => p.LogoWidth).HasColumnType("smallint");
        profile.Property(p => p.LogoHeight).HasColumnType("smallint");
        profile.Property(p => p.RowVersion).IsRowVersion();
        profile.HasIndex(p => p.CurrentVersionId);
        profile.HasOne<CompanyProfileVersion>().WithMany().HasForeignKey(p => p.CurrentVersionId).OnDelete(DeleteBehavior.NoAction);
    }
}
