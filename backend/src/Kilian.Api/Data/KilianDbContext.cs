using Kilian.Api.Articles;
using Kilian.Api.Categories;
using Kilian.Api.History;
using Kilian.Api.ProceedsAccounts;
using Kilian.Api.TaxRates;
using Kilian.Api.Vendors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Kilian.Api.Data;

public sealed class KilianDbContext(DbContextOptions<KilianDbContext> options) : DbContext(options)
{
    /// <summary>Case-insensitive, accent-sensitive; sorts German names sensibly.</summary>
    public const string NameCollation = "Latin1_General_100_CI_AS";

    public DbSet<Vendor> Vendors => Set<Vendor>();

    public DbSet<TaxRate> TaxRates => Set<TaxRate>();

    public DbSet<ProceedsAccount> ProceedsAccounts => Set<ProceedsAccount>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<Article> Articles => Set<Article>();

    public DbSet<ArticleEan> ArticleEans => Set<ArticleEan>();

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

        modelBuilder.HasSequence<int>("CustomEanNumbers").StartsAt(0).IncrementsBy(1).HasMin(0).HasMax(99999).IsCyclic(false);

        modelBuilder.Entity<Article>(article =>
        {
            article.ToTable("Articles", table =>
            {
                table.HasCheckConstraint("CK_Articles_BuyingPrice", "[BuyingPrice] > 0 AND [BuyingPrice] <= 99999.99");
                table.HasCheckConstraint("CK_Articles_SellingPrice", "[SellingPrice] > 0 AND [SellingPrice] <= 99999.99");
            });
            article.HasKey(a => a.Id);
            article.Property(a => a.Id).ValueGeneratedNever();
            // Identity on a non-key column: the database assigns the number on insert and it is never written afterwards.
            article.Property(a => a.ArticleNumber).UseIdentityColumn().ValueGeneratedOnAdd().Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);
            article.Property(a => a.Name).HasMaxLength(Article.NameMaxLength).UseCollation(NameCollation).IsRequired();
            article.Property(a => a.BuyingPrice).HasPrecision(7, 2);
            article.Property(a => a.SellingPrice).HasPrecision(7, 2);
            article.Property(a => a.RowVersion).IsRowVersion();
            article.HasIndex(a => a.ArticleNumber).IsUnique();
            article.HasIndex(a => new { a.Name, a.ArticleNumber }).IncludeProperties(a => new { a.VendorId, a.CategoryId, a.BuyingPrice, a.SellingPrice, a.IsActive });
            article.HasIndex(a => new { a.VendorId, a.IsActive });
            article.HasIndex(a => new { a.CategoryId, a.IsActive });
            article.HasOne(a => a.Vendor).WithMany().HasForeignKey(a => a.VendorId).OnDelete(DeleteBehavior.NoAction);
            article.HasOne(a => a.Category).WithMany().HasForeignKey(a => a.CategoryId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<ArticleEan>(ean =>
        {
            ean.ToTable("ArticleEans", table => table.HasCheckConstraint("CK_ArticleEans_Ean", "[Ean] NOT LIKE '%[^0-9]%' AND LEN([Ean]) IN (8, 13)"));
            ean.HasKey(e => e.Ean);
            ean.Property(e => e.Ean).HasMaxLength(ArticleEan.EanMaxLength).IsUnicode(false).ValueGeneratedNever();
            ean.Property(e => e.IsCustom).HasComputedColumnSql("CASE WHEN LEN([Ean]) = 13 AND LEFT([Ean], 7) = '2100000' THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END", stored: true);
            ean.HasIndex(e => e.ArticleId);
            // A filtered index cannot use a computed column, so the "one custom EAN per article" rule is a unique index over
            // (ArticleId, CustomSlot): custom EANs all have the empty slot, every other EAN is already unique by itself.
            ean.Property(e => e.CustomSlot).HasMaxLength(ArticleEan.EanMaxLength).IsUnicode(false)
                .HasComputedColumnSql("CASE WHEN LEN([Ean]) = 13 AND LEFT([Ean], 7) = '2100000' THEN CAST('' AS varchar(13)) ELSE [Ean] END", stored: true);
            ean.HasIndex(e => new { e.ArticleId, e.CustomSlot }).IsUnique().HasDatabaseName("UX_ArticleEans_OneCustom");
            ean.HasOne(e => e.Article).WithMany(a => a.Eans).HasForeignKey(e => e.ArticleId).OnDelete(DeleteBehavior.Cascade);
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
