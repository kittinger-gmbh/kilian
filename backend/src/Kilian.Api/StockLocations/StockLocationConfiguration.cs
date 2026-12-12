using Kilian.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kilian.Api.StockLocations;

public sealed class StockLocationConfiguration : IEntityTypeConfiguration<StockLocation>
{
    public void Configure(EntityTypeBuilder<StockLocation> location)
    {
        location.ToTable("StockLocations");
        location.HasKey(l => l.Id);
        location.Property(l => l.Id).ValueGeneratedNever();
        location.Property(l => l.Name).HasMaxLength(StockLocation.NameMaxLength).UseCollation(KilianDbContext.NameCollation).IsRequired();
        location.Property(l => l.RowVersion).IsRowVersion();
        location.HasIndex(l => l.Name).IsUnique();
    }
}
