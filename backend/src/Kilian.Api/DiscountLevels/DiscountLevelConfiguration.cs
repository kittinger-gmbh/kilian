using Kilian.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.DiscountLevels;

public sealed class DiscountLevelConfiguration : IEntityTypeConfiguration<DiscountLevel>
{
    public void Configure(EntityTypeBuilder<DiscountLevel> level)
    {
        level.ToTable("DiscountLevels", table => table.HasCheckConstraint("CK_DiscountLevels_Percent", "[Percent] BETWEEN 0 AND 100"));
        level.HasKey(l => l.Id);
        level.Property(l => l.Id).ValueGeneratedNever();
        level.Property(l => l.Name).HasMaxLength(DiscountLevel.NameMaxLength).UseCollation(KilianDbContext.NameCollation).IsRequired();
        level.Property(l => l.Percent).HasPrecision(5, 2);
        level.Property(l => l.RowVersion).IsRowVersion();
        level.HasIndex(l => l.Name).IsUnique();
        level.HasIndex(l => l.IsDefault).IsUnique().HasFilter("[IsDefault] = 1").HasDatabaseName("UX_DiscountLevels_OneDefault");
    }
}
