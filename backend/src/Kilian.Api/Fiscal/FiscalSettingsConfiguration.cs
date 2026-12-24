using Kilian.Api.Company;
using Kilian.Api.Pos;
using Kilian.Api.Registers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.Fiscal;

public sealed class FiscalSettingsConfiguration : IEntityTypeConfiguration<FiscalSettings>
{
    public void Configure(EntityTypeBuilder<FiscalSettings> settings)
    {
        settings.ToTable("FiscalSettings", table =>
        {
            table.HasCheckConstraint("CK_FiscalSettings_Id", "[Id] = 1");
            table.HasCheckConstraint("CK_FiscalSettings_ScuRegistered", FiscalModel.StampCheck("ScuRegistered"));
        });
        settings.HasKey(f => f.Id);
        settings.Property(f => f.Id).HasColumnType("tinyint").ValueGeneratedNever();
        settings.Property(f => f.ScuRegisteredByName).HasMaxLength(FiscalModel.StampNameMaxLength);
        settings.Property(f => f.RowVersion).IsRowVersion();
        settings.HasData(new FiscalSettings { Id = FiscalSettings.SingleId });
    }
}
