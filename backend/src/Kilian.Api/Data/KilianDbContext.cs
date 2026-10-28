using Kilian.Api.Vendors;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Data;

public sealed class KilianDbContext(DbContextOptions<KilianDbContext> options) : DbContext(options)
{
    /// <summary>Case-insensitive, accent-sensitive; sorts German names sensibly.</summary>
    public const string NameCollation = "Latin1_General_100_CI_AS";

    public DbSet<Vendor> Vendors => Set<Vendor>();

    public DbSet<VendorHistoryEntry> VendorHistoryEntries => Set<VendorHistoryEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Vendor>(vendor =>
        {
            vendor.ToTable("Vendors");
            vendor.HasKey(v => v.Id);
            vendor.Property(v => v.Id).ValueGeneratedNever();
            vendor.Property(v => v.Name).HasMaxLength(Vendor.NameMaxLength).UseCollation(NameCollation).IsRequired();
            vendor.Property(v => v.CalculationFactor).HasPrecision(3, 2);
            vendor.Property(v => v.RowVersion).IsRowVersion();
            vendor.HasIndex(v => v.Name).IsUnique();
        });

        modelBuilder.Entity<VendorHistoryEntry>(entry =>
        {
            entry.ToTable("VendorHistoryEntries");
            entry.HasKey(e => e.Id);
            entry.Property(e => e.Id).UseIdentityColumn();
            entry.Property(e => e.Event).HasConversion<byte>();
            entry.Property(e => e.ActorId).HasMaxLength(VendorHistoryEntry.ActorIdMaxLength).IsRequired();
            entry.Property(e => e.ActorName).HasMaxLength(VendorHistoryEntry.ActorNameMaxLength).IsRequired();
            entry.Property(e => e.Changes).IsRequired();
            // Deliberately no foreign key to Vendors: entries survive the vendor's deletion.
            entry.HasIndex(e => new { e.VendorId, e.OccurredAt, e.Id });
        });
    }
}
