using Kilian.Api.Categories;
using Kilian.Api.History;
using Kilian.Api.ProceedsAccounts;
using Kilian.Api.TaxRates;
using Kilian.Api.Vendors;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Data;

public sealed class KilianDbContext(DbContextOptions<KilianDbContext> options) : DbContext(options)
{
    /// <summary>Case-insensitive, accent-sensitive; sorts German names sensibly.</summary>
    public const string NameCollation = "Latin1_General_100_CI_AS";

    public DbSet<Vendor> Vendors => Set<Vendor>();

    public DbSet<TaxRate> TaxRates => Set<TaxRate>();

    public DbSet<ProceedsAccount> ProceedsAccounts => Set<ProceedsAccount>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<HistoryEntry> HistoryEntries => Set<HistoryEntry>();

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

        modelBuilder.Entity<TaxRate>(rate =>
        {
            rate.ToTable("TaxRates", table => table.HasCheckConstraint("CK_TaxRates_Percentage", "[Percentage] >= 0 AND [Percentage] <= 100"));
            rate.HasKey(r => r.Id);
            rate.Property(r => r.Id).ValueGeneratedNever();
            rate.Property(r => r.Percentage).HasPrecision(5, 2);
            rate.Property(r => r.RowVersion).IsRowVersion();
            rate.HasIndex(r => r.Percentage).IsUnique();
        });

        modelBuilder.Entity<ProceedsAccount>(account =>
        {
            account.ToTable("ProceedsAccounts", table => table.HasCheckConstraint("CK_ProceedsAccounts_AccountNumber", "[AccountNumber] >= 4000 AND [AccountNumber] <= 4999"));
            account.HasKey(a => a.Id);
            account.Property(a => a.Id).ValueGeneratedNever();
            account.Property(a => a.AccountNumber).HasColumnType("smallint");
            account.Property(a => a.Name).HasMaxLength(ProceedsAccount.NameMaxLength).UseCollation(NameCollation).IsRequired();
            account.Property(a => a.RowVersion).IsRowVersion();
            account.HasIndex(a => a.AccountNumber).IsUnique();
            account.HasIndex(a => a.Name).IsUnique();
            account.HasIndex(a => a.TaxRateId);
            account.HasOne(a => a.TaxRate).WithMany().HasForeignKey(a => a.TaxRateId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<Category>(category =>
        {
            category.ToTable("Categories");
            category.HasKey(c => c.Id);
            category.Property(c => c.Id).ValueGeneratedNever();
            category.Property(c => c.Name).HasMaxLength(Category.NameMaxLength).UseCollation(NameCollation).IsRequired();
            category.Property(c => c.RowVersion).IsRowVersion();
            // A unique index treats NULL as a value, so two top-level categories with the same name collide; HasFilter(null)
            // keeps EF from adding the default "[ParentId] IS NOT NULL" filter that would let them through.
            category.HasIndex(c => new { c.ParentId, c.Name }).IsUnique().HasFilter(null);
            category.HasIndex(c => c.ProceedsAccountId);
            category.HasOne(c => c.Parent).WithMany(c => c.Subcategories).HasForeignKey(c => c.ParentId).OnDelete(DeleteBehavior.NoAction);
            category.HasOne(c => c.ProceedsAccount).WithMany().HasForeignKey(c => c.ProceedsAccountId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<HistoryEntry>(entry =>
        {
            entry.ToTable("HistoryEntries");
            entry.HasKey(e => e.Id);
            entry.Property(e => e.Id).UseIdentityColumn();
            entry.Property(e => e.EntityType).HasConversion<byte>();
            entry.Property(e => e.Event).HasConversion<byte>();
            entry.Property(e => e.ActorId).HasMaxLength(HistoryEntry.ActorIdMaxLength).IsRequired();
            entry.Property(e => e.ActorName).HasMaxLength(HistoryEntry.ActorNameMaxLength).IsRequired();
            entry.Property(e => e.CausedByName).HasMaxLength(HistoryEntry.CausedByNameMaxLength);
            entry.Property(e => e.Changes).IsRequired();
            // Deliberately no foreign key: entries survive the item's deletion.
            entry.HasIndex(e => new { e.EntityType, e.EntityId, e.OccurredAt, e.Id });
        });
    }
}
