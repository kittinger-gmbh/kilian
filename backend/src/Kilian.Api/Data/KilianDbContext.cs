using Kilian.Api.Articles;
using Kilian.Api.CardTerminals;
using Kilian.Api.Categories;
using Kilian.Api.Customers;
using Kilian.Api.DiscountLevels;
using Kilian.Api.History;
using Kilian.Api.Inventory;
using Kilian.Api.Labels;
using Kilian.Api.MovementReasons;
using Kilian.Api.Pos;
using Kilian.Api.Printers;
using Kilian.Api.ProceedsAccounts;
using Kilian.Api.Registers;
using Kilian.Api.Stock;
using Kilian.Api.StockLocations;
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

    public DbSet<StockLocation> StockLocations => Set<StockLocation>();

    public DbSet<MovementReason> MovementReasons => Set<MovementReason>();

    public DbSet<StockMovement> StockMovements => Set<StockMovement>();

    public DbSet<StockMovementLocation> StockMovementLocations => Set<StockMovementLocation>();

    public DbSet<StockMovementLine> StockMovementLines => Set<StockMovementLine>();

    public DbSet<StockMovementLineCount> StockMovementLineCounts => Set<StockMovementLineCount>();

    public DbSet<StockEntry> StockEntries => Set<StockEntry>();

    /// <summary>The ledger summed per article and location (indexed view <c>ArticleLocationStock</c>, read-only).</summary>
    public DbSet<ArticleLocationStock> ArticleLocationStocks => Set<ArticleLocationStock>();

    public DbSet<InventoryRun> InventoryRuns => Set<InventoryRun>();

    public DbSet<InventoryEntry> InventoryEntries => Set<InventoryEntry>();

    public DbSet<InventoryBookingLine> InventoryBookingLines => Set<InventoryBookingLine>();

    public DbSet<HistoryEntry> HistoryEntries => Set<HistoryEntry>();

    public DbSet<LabelPrintJob> LabelPrintJobs => Set<LabelPrintJob>();

    public DbSet<Printer> Printers => Set<Printer>();

    public DbSet<PrinterState> PrinterStates => Set<PrinterState>();

    public DbSet<PrinterCommand> PrinterCommands => Set<PrinterCommand>();

    public DbSet<CardTerminal> CardTerminals => Set<CardTerminal>();

    public DbSet<CardPayment> CardPayments => Set<CardPayment>();

    public DbSet<CardRefund> CardRefunds => Set<CardRefund>();

    public DbSet<Register> Registers => Set<Register>();

    public DbSet<RegisterState> RegisterStates => Set<RegisterState>();

    public DbSet<RegisterDay> RegisterDays => Set<RegisterDay>();

    public DbSet<RegisterDayClosing> RegisterDayClosings => Set<RegisterDayClosing>();

    public DbSet<RegisterTransaction> RegisterTransactions => Set<RegisterTransaction>();

    public DbSet<RegisterSaleLine> RegisterSaleLines => Set<RegisterSaleLine>();

    public DbSet<RegisterSaleTaxTotal> RegisterSaleTaxTotals => Set<RegisterSaleTaxTotal>();

    public DbSet<Customer> Customers => Set<Customer>();

    public DbSet<CustomerCardNumber> CustomerCardNumbers => Set<CustomerCardNumber>();

    public DbSet<DiscountLevel> DiscountLevels => Set<DiscountLevel>();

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
            account.ToTable("ProceedsAccounts", table => table.HasCheckConstraint(
                "CK_ProceedsAccounts_AccountNumber",
                "([AccountNumber] BETWEEN 2000 AND 2999 AND [TaxRateId] IS NULL) OR ([AccountNumber] BETWEEN 4000 AND 4999 AND [TaxRateId] IS NOT NULL)"));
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
            category.Property(c => c.NoCustomerDiscount).HasDefaultValue(false);
            // A unique index treats NULL as a value, so two top-level categories with the same name collide; HasFilter(null)
            // keeps EF from adding the default "[ParentId] IS NOT NULL" filter that would let them through.
            category.HasIndex(c => new { c.ParentId, c.Name }).IsUnique().HasFilter(null);
            category.HasIndex(c => c.ProceedsAccountId);
            category.HasOne(c => c.Parent).WithMany(c => c.Subcategories).HasForeignKey(c => c.ParentId).OnDelete(DeleteBehavior.NoAction);
            category.HasOne(c => c.ProceedsAccount).WithMany().HasForeignKey(c => c.ProceedsAccountId).OnDelete(DeleteBehavior.NoAction);
        });

        // The migration makes this sequence NO CACHE (EF has no API for it): a restart must not leave large gaps, and the order must be
        // strictly increasing (gaps after a rollback are harmless).
        modelBuilder.HasSequence<long>("ArticleEanOrder").StartsAt(1).IncrementsBy(1).IsCyclic(false);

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
            // The article number is gone from the application. The column stays for the previous release (rollback) and is a shadow
            // property that no code reads or writes; the database still assigns it on insert (identity). A follow-up drops it.
            article.Property<int>("ArticleNumber").UseIdentityColumn().ValueGeneratedOnAdd().Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);
            article.Property(a => a.Name).HasMaxLength(Article.NameMaxLength).UseCollation(NameCollation).IsRequired();
            article.Property(a => a.BuyingPrice).HasPrecision(7, 2);
            article.Property(a => a.SellingPrice).HasPrecision(7, 2);
            article.Property(a => a.Valuation).HasPrecision(7, 2);
            article.Property(a => a.RowVersion).IsRowVersion();
            article.Property(a => a.ManufacturerNumber).HasMaxLength(Article.ManufacturerNumberMaxLength).UseCollation(NameCollation);
            article.HasIndex("ArticleNumber").IsUnique();
            article.HasIndex("Name", "ArticleNumber").IncludeProperties(a => new { a.VendorId, a.CategoryId, a.BuyingPrice, a.SellingPrice, a.IsActive });
            article.HasIndex(a => new { a.VendorId, a.ManufacturerNumber }).IsUnique().HasFilter("[ManufacturerNumber] IS NOT NULL");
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
            ean.HasIndex(e => e.ArticleId, "IX_ArticleEans_ArticleId");
            // A filtered index cannot use a computed column, so the "one custom EAN per article" rule is a unique index over
            // (ArticleId, CustomSlot): custom EANs all have the empty slot, every other EAN is already unique by itself.
            ean.Property(e => e.CustomSlot).HasMaxLength(ArticleEan.EanMaxLength).IsUnicode(false)
                .HasComputedColumnSql("CASE WHEN LEN([Ean]) = 13 AND LEFT([Ean], 7) = '2100000' THEN CAST('' AS varchar(13)) ELSE [Ean] END", stored: true);
            ean.HasIndex(e => new { e.ArticleId, e.CustomSlot }).IsUnique().HasDatabaseName("UX_ArticleEans_OneCustom");
            // Main EAN and insertion order (feature 006, data-model.md): IsMain is unique per article (filtered index); AddedOrder comes from the
            // sequence in insertion order and is never changed afterwards.
            ean.Property(e => e.IsMain).HasDefaultValue(false);
            ean.HasIndex(e => e.ArticleId, "UX_ArticleEans_OneMain").IsUnique().HasFilter("[IsMain] = 1");
            ean.Property(e => e.AddedOrder).HasDefaultValueSql("NEXT VALUE FOR ArticleEanOrder")
                .Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
            ean.HasIndex(e => new { e.ArticleId, e.AddedOrder }, "IX_ArticleEans_ArticleId_AddedOrder");
            ean.HasOne(e => e.Article).WithMany(a => a.Eans).HasForeignKey(e => e.ArticleId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StockLocation>(location =>
        {
            location.ToTable("StockLocations");
            location.HasKey(l => l.Id);
            location.Property(l => l.Id).ValueGeneratedNever();
            location.Property(l => l.Name).HasMaxLength(StockLocation.NameMaxLength).UseCollation(NameCollation).IsRequired();
            location.Property(l => l.RowVersion).IsRowVersion();
            location.HasIndex(l => l.Name).IsUnique();
        });

        modelBuilder.Entity<MovementReason>(reason =>
        {
            reason.ToTable("MovementReasons");
            reason.HasKey(r => r.Id);
            reason.Property(r => r.Id).ValueGeneratedNever();
            reason.Property(r => r.Name).HasMaxLength(MovementReason.NameMaxLength).UseCollation(NameCollation).IsRequired();
            reason.Property(r => r.FixedKind).HasConversion<byte?>().HasColumnType("tinyint");
            reason.Property(r => r.CorrectionDirection).HasConversion<byte>().HasColumnType("tinyint").HasDefaultValue(CorrectionDirection.Both);
            reason.Property(r => r.RowVersion).IsRowVersion();
            reason.HasIndex(r => r.Name).IsUnique();
            reason.HasIndex(r => r.FixedKind).IsUnique().HasFilter("[FixedKind] IS NOT NULL");
            reason.HasData(
                new { Id = MovementReason.PurchaseId, Name = "Einkauf", IsActive = true, FixedKind = (MovementReasonKind?)MovementReasonKind.Purchase, CorrectionDirection = CorrectionDirection.Both },
                new { Id = MovementReason.SaleId, Name = "Verkauf", IsActive = true, FixedKind = (MovementReasonKind?)MovementReasonKind.Sale, CorrectionDirection = CorrectionDirection.Both },
                new { Id = MovementReason.TransferId, Name = "Umlagerung", IsActive = true, FixedKind = (MovementReasonKind?)MovementReasonKind.Transfer, CorrectionDirection = CorrectionDirection.Both },
                new { Id = MovementReason.ReversalId, Name = "Storno", IsActive = true, FixedKind = (MovementReasonKind?)MovementReasonKind.Reversal, CorrectionDirection = CorrectionDirection.Both },
                new { Id = MovementReason.InventoryId, Name = "Inventur", IsActive = true, FixedKind = (MovementReasonKind?)MovementReasonKind.Inventory, CorrectionDirection = CorrectionDirection.Both });
        });

        modelBuilder.Entity<StockMovement>(movement =>
        {
            movement.ToTable("StockMovements", table =>
            {
                table.HasCheckConstraint("CK_StockMovements_DeliveryNoLocations", "[Type] <> 1 OR ([SourceLocationId] IS NULL AND [DestinationLocationId] IS NULL)");
                table.HasCheckConstraint("CK_StockMovements_TransferNoVendor", "[Type] <> 2 OR [VendorId] IS NULL");
                table.HasCheckConstraint("CK_StockMovements_CorrectionNoVendorNoLocations", "[Type] <> 3 OR ([VendorId] IS NULL AND [SourceLocationId] IS NULL AND [DestinationLocationId] IS NULL)");
                table.HasCheckConstraint("CK_StockMovements_FinalizedHasDate", "[Status] <> 2 OR [FinalizedAt] IS NOT NULL");
                table.HasCheckConstraint("CK_StockMovements_FinalizedHasEffectiveAt", "[Status] <> 2 OR [EffectiveAt] IS NOT NULL");
            });
            movement.HasKey(m => m.Id);
            movement.Property(m => m.Id).ValueGeneratedNever();
            movement.Property(m => m.Type).HasConversion<byte>();
            movement.Property(m => m.Status).HasConversion<byte>();
            movement.Property(m => m.CreatedById).HasMaxLength(HistoryEntry.ActorIdMaxLength).IsRequired();
            movement.Property(m => m.CreatedByName).HasMaxLength(HistoryEntry.ActorNameMaxLength).IsRequired();
            movement.Property(m => m.LastChangedById).HasMaxLength(HistoryEntry.ActorIdMaxLength).IsRequired();
            movement.Property(m => m.LastChangedByName).HasMaxLength(HistoryEntry.ActorNameMaxLength).IsRequired();
            movement.Property(m => m.FinalizedByName).HasMaxLength(HistoryEntry.ActorNameMaxLength);
            movement.Property(m => m.RowVersion).IsRowVersion();
            movement.HasIndex(m => m.RevertsMovementId).IsUnique().HasFilter("[RevertsMovementId] IS NOT NULL");
            // The list's order, covering the header filters: count, filter and page ids never touch the clustered table (Azure SQL Basic, 5 DTU).
            movement.HasIndex(m => new { m.Status, m.EffectiveAt, m.Id }).IsDescending(false, true, true)
                .IncludeProperties(m => new { m.Type, m.ReasonId, m.VendorId, m.SourceLocationId, m.DestinationLocationId });
            movement.HasIndex(m => m.InventoryRunId).IsUnique().HasFilter("[InventoryRunId] IS NOT NULL");
            movement.HasIndex(m => new { m.Status, m.LastChangedAt }).IsDescending(false, true);
            movement.HasIndex(m => m.VendorId);
            movement.HasIndex(m => m.ReasonId);
            movement.HasIndex(m => m.SourceLocationId);
            movement.HasIndex(m => m.DestinationLocationId);
            movement.HasOne<MovementReason>().WithMany().HasForeignKey(m => m.ReasonId).OnDelete(DeleteBehavior.NoAction);
            movement.HasOne<Vendor>().WithMany().HasForeignKey(m => m.VendorId).OnDelete(DeleteBehavior.NoAction);
            movement.HasOne<StockLocation>().WithMany().HasForeignKey(m => m.SourceLocationId).OnDelete(DeleteBehavior.NoAction);
            movement.HasOne<StockLocation>().WithMany().HasForeignKey(m => m.DestinationLocationId).OnDelete(DeleteBehavior.NoAction);
            movement.HasOne<StockMovement>().WithMany().HasForeignKey(m => m.RevertsMovementId).OnDelete(DeleteBehavior.NoAction);
            movement.HasOne<InventoryRun>().WithMany().HasForeignKey(m => m.InventoryRunId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<StockMovementLocation>(entry =>
        {
            entry.ToTable("StockMovementLocations");
            entry.HasKey(l => new { l.MovementId, l.LocationId });
            entry.HasOne<StockMovement>().WithMany(m => m.Locations).HasForeignKey(l => l.MovementId).OnDelete(DeleteBehavior.Cascade);
            entry.HasOne<StockLocation>().WithMany().HasForeignKey(l => l.LocationId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<StockMovementLine>(line =>
        {
            line.ToTable("StockMovementLines");
            line.HasKey(l => l.Id);
            line.Property(l => l.Id).ValueGeneratedNever();
            line.Property(l => l.ArticleName).HasMaxLength(Article.NameMaxLength).IsRequired();
            line.Property(l => l.EnteredAs).HasConversion<byte?>().HasColumnType("tinyint");
            line.Property(l => l.Quantity).HasPrecision(8, 3);
            line.Property(l => l.BaseStock).HasPrecision(9, 3);
            // NULL counts as a value (a transfer line has no location); HasFilter(null) removes EF's default "IS NOT NULL" filter.
            line.HasIndex(l => new { l.MovementId, l.ArticleId, l.LocationId }).IsUnique().HasFilter(null).IncludeProperties(l => l.Quantity);
            line.HasIndex(l => l.ArticleId);
            // The Von/Nach filters of the movement list: the correction lines at one location (only correction lines have a location).
            line.HasIndex(l => new { l.LocationId, l.MovementId }).IncludeProperties(l => l.Quantity);
            line.HasOne<StockMovement>().WithMany(m => m.Lines).HasForeignKey(l => l.MovementId).OnDelete(DeleteBehavior.Cascade);
            line.HasOne<Article>().WithMany().HasForeignKey(l => l.ArticleId).OnDelete(DeleteBehavior.SetNull);
            line.HasOne<StockLocation>().WithMany().HasForeignKey(l => l.LocationId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<StockMovementLineCount>(count =>
        {
            count.ToTable("StockMovementLineCounts");
            count.HasKey(c => new { c.LineId, c.LocationId });
            count.Property(c => c.Quantity).HasPrecision(8, 3);
            count.HasOne<StockMovementLine>().WithMany(l => l.Counts).HasForeignKey(c => c.LineId).OnDelete(DeleteBehavior.Cascade);
            count.HasOne<StockLocation>().WithMany().HasForeignKey(c => c.LocationId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<StockEntry>(entry =>
        {
            entry.ToTable("StockEntries", table => table.HasCheckConstraint("CK_StockEntries_Delta", "[Delta] <> 0"));
            entry.HasKey(e => e.Id);
            entry.Property(e => e.Id).UseIdentityColumn();
            entry.Property(e => e.Delta).HasPrecision(8, 3);
            entry.Property(e => e.EffectiveAt).HasDefaultValueSql("SYSUTCDATETIME()");
            entry.HasIndex(e => e.MovementId);
            // Also covers the article's movement list (the movement of each row) without a lookup per ledger row.
            entry.HasIndex(e => new { e.ArticleId, e.LocationId }).IncludeProperties(e => new { e.Delta, e.MovementId, e.EffectiveAt });
            entry.HasIndex(e => new { e.LocationId, e.ArticleId, e.EffectiveAt }).IncludeProperties(e => e.Delta);
            entry.HasOne<StockMovement>().WithMany().HasForeignKey(e => e.MovementId).OnDelete(DeleteBehavior.NoAction);
            entry.HasOne<Article>().WithMany().HasForeignKey(e => e.ArticleId).OnDelete(DeleteBehavior.NoAction);
            entry.HasOne<StockLocation>().WithMany().HasForeignKey(e => e.LocationId).OnDelete(DeleteBehavior.NoAction);
        });

        // The indexed view is created by the migration (AddReadIndexes); NOEXPAND makes every edition read its stored rows instead of
        // summing the ledger again.
        modelBuilder.Entity<ArticleLocationStock>(stock =>
        {
            stock.HasNoKey();
            stock.ToTable((string?)null);
            stock.ToSqlQuery("SELECT [ArticleId], [LocationId], [Quantity] FROM [dbo].[ArticleLocationStock] WITH (NOEXPAND)");
            stock.Property(s => s.Quantity).HasPrecision(18, 3);
        });

        modelBuilder.Entity<LabelPrintJob>(job =>
        {
            job.ToTable("LabelPrintJobs", table =>
            {
                table.HasCheckConstraint("CK_LabelPrintJobs_ArticleCount", "[ArticleCount] BETWEEN 1 AND 500");
                table.HasCheckConstraint("CK_LabelPrintJobs_LabelCount", "[LabelCount] BETWEEN 1 AND 25000");
                table.HasCheckConstraint("CK_LabelPrintJobs_Status", "[Status] BETWEEN 0 AND 4");
            });
            job.HasKey(j => j.Id);
            job.Property(j => j.Id).ValueGeneratedNever();
            job.Property(j => j.ActorId).HasMaxLength(HistoryEntry.ActorIdMaxLength).IsRequired();
            job.Property(j => j.Items).IsRequired();
            job.Property(j => j.ItemsHash).HasColumnType("binary(32)").IsRequired();
            job.Property(j => j.Status).HasConversion<byte>();
            job.Property(j => j.Reason).HasMaxLength(32).IsUnicode(false);
            job.HasIndex(j => j.CreatedAt).HasDatabaseName("IX_LabelPrintJobs_CreatedAt");
        });

        // Selectable printers (feature 011, data-model.md). No foreign key from the operational tables to Printers.
        modelBuilder.Entity<Printer>(printer =>
        {
            printer.ToTable("Printers");
            printer.HasKey(p => p.Id);
            printer.Property(p => p.Id).ValueGeneratedNever();
            printer.Property(p => p.Name).HasMaxLength(Printer.NameMaxLength).UseCollation(NameCollation).IsRequired();
            printer.Property<string>("NameKey").HasMaxLength(Printer.NameMaxLength).HasComputedColumnSql("UPPER([Name])", stored: true).IsRequired();
            printer.Property(p => p.Model).HasConversion<byte>();
            printer.Property(p => p.CertificateDer).HasColumnType("varbinary(4096)");
            printer.Property(p => p.CertificateThumbprint).HasColumnType("char(40)");
            printer.Property(p => p.RowVersion).IsRowVersion();
            printer.HasIndex("NameKey").IsUnique().HasDatabaseName("UX_Printers_NameKey");
            printer.HasIndex(p => p.IsDefault).IsUnique().HasFilter("[IsDefault] = 1").HasDatabaseName("UX_Printers_Default");
            printer.HasIndex(p => p.CertificateThumbprint).IsUnique().HasFilter("[CertificateThumbprint] IS NOT NULL").HasDatabaseName("UX_Printers_CertificateThumbprint");
        });

        modelBuilder.Entity<PrinterState>(state =>
        {
            state.ToTable("PrinterStates", table => table.HasCheckConstraint("CK_PrinterStates_Status", "[Status] IS NULL OR [Status] BETWEEN 0 AND 4"));
            state.HasKey(s => s.PrinterId);
            state.Property(s => s.PrinterId).ValueGeneratedNever();
            state.Property(s => s.Status).HasConversion<byte?>();
            state.Property(s => s.Message).HasMaxLength(PrinterState.MessageMaxLength);
            state.Property(s => s.Queue).HasDefaultValue("[]").IsRequired();
            state.Property(s => s.QueueMore).HasDefaultValue(0);
            state.HasOne<Printer>().WithOne().HasForeignKey<PrinterState>(s => s.PrinterId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PrinterCommand>(command =>
        {
            command.ToTable("PrinterCommands", table =>
            {
                table.HasCheckConstraint("CK_PrinterCommands_Command", "[Command] = 0");
                table.HasCheckConstraint("CK_PrinterCommands_Status", "[Status] BETWEEN 0 AND 3");
            });
            command.HasKey(c => c.Id);
            command.Property(c => c.Id).ValueGeneratedNever();
            command.Property(c => c.Command).HasConversion<byte>();
            command.Property(c => c.ActorId).HasMaxLength(HistoryEntry.ActorIdMaxLength).IsRequired();
            command.Property(c => c.Status).HasConversion<byte>();
            command.HasIndex(c => c.CreatedAt).HasDatabaseName("IX_PrinterCommands_CreatedAt");
        });

        // Card payments with SumUp Solo (feature 013, data-model.md).
        modelBuilder.Entity<CardTerminal>(terminal =>
        {
            terminal.ToTable("CardTerminals", table => table.HasCheckConstraint(
                "CK_CardTerminals_MenuLockSupport", "[MenuLockSupport] IN ('supported', 'unsupported', 'unknown')"));
            terminal.HasKey(t => t.Id);
            terminal.Property(t => t.Id).ValueGeneratedNever();
            terminal.Property(t => t.Name).HasMaxLength(CardTerminal.NameMaxLength).UseCollation(NameCollation).IsRequired();
            terminal.Property<string>("NameKey").HasMaxLength(CardTerminal.NameMaxLength).HasComputedColumnSql("UPPER([Name])", stored: true).IsRequired();
            terminal.Property(t => t.ReaderId).HasColumnType("varchar(40)").IsRequired();
            terminal.Property(t => t.DeviceIdentifier).HasColumnType("varchar(64)");
            terminal.Property(t => t.DeviceModel).HasColumnType("varchar(20)").IsRequired();
            terminal.Property(t => t.MenuLockError).HasColumnType("varchar(30)");
            terminal.Property(t => t.MenuLockSupport).HasColumnType("varchar(12)").HasDefaultValue(MenuLockSupports.Unknown).IsRequired();
            terminal.Property(t => t.PinVersion).HasColumnType("varchar(64)");
            terminal.Property(t => t.IsActive).HasDefaultValue(true);
            terminal.Property(t => t.RowVersion).IsRowVersion();
            terminal.HasIndex("NameKey").IsUnique().HasDatabaseName("UX_CardTerminals_NameKey");
            terminal.HasIndex(t => t.ReaderId).IsUnique().HasDatabaseName("UX_CardTerminals_ReaderId");
        });

        modelBuilder.Entity<CardPayment>(payment =>
        {
            payment.ToTable("CardPayments", table =>
            {
                table.HasCheckConstraint("CK_CardPayments_Status", "[Status] BETWEEN 1 AND 9");
                table.HasCheckConstraint("CK_CardPayments_Progress", "[Progress] IS NULL OR [Progress] BETWEEN 1 AND 4");
                table.HasCheckConstraint("CK_CardPayments_Amounts", "[Total] > 0 AND [CashPart] >= 0 AND [CashPart] < [Total] AND [Amount] = [Total] - [CashPart] AND [Amount] > 0");
            });
            payment.HasKey(p => p.Id);
            payment.Property(p => p.Id).ValueGeneratedNever();
            payment.Property(p => p.TerminalName).HasMaxLength(CardPayment.TerminalNameMaxLength).IsRequired();
            payment.Property(p => p.SaleRequest).HasColumnType("nvarchar(max)").IsRequired();
            payment.Property(p => p.Total).HasPrecision(9, 2);
            payment.Property(p => p.CashPart).HasPrecision(9, 2);
            payment.Property(p => p.Amount).HasPrecision(9, 2);
            payment.Property(p => p.Status).HasConversion<byte>().HasColumnType("tinyint");
            payment.Property(p => p.Progress).HasConversion<byte?>().HasColumnType("tinyint");
            payment.Property(p => p.CheckoutId).HasColumnType("varchar(64)");
            payment.Property(p => p.ClientTransactionId).HasColumnType("varchar(64)");
            payment.Property(p => p.SumUpTransactionId).HasColumnType("varchar(64)");
            payment.Property(p => p.TransactionCode).HasColumnType("varchar(32)");
            payment.Property(p => p.FailureCode).HasColumnType("varchar(30)");
            payment.Property(p => p.StartedByName).HasMaxLength(HistoryEntry.ActorNameMaxLength).IsRequired();
            payment.Property(p => p.ResolvedByName).HasMaxLength(HistoryEntry.ActorNameMaxLength);
            payment.HasIndex(p => p.SaleId).IsUnique().HasDatabaseName("UX_CardPayments_SaleId");
            // One active payment (starting, running, timingOut, unclear) per register and per terminal (research R9).
            payment.HasIndex(p => p.RegisterId).IsUnique().HasFilter("[Status] IN (1, 2, 3, 4)").HasDatabaseName("UX_CardPayments_ActivePerRegister");
            payment.HasIndex(p => p.TerminalId).IsUnique().HasFilter("[Status] IN (1, 2, 3, 4)").HasDatabaseName("UX_CardPayments_ActivePerTerminal");
            payment.HasIndex(p => new { p.Status, p.Deadline }).HasDatabaseName("IX_CardPayments_Status_Deadline");
            payment.HasOne<Register>().WithMany().HasForeignKey(p => p.RegisterId).OnDelete(DeleteBehavior.NoAction);
            payment.HasOne<CardTerminal>().WithMany().HasForeignKey(p => p.TerminalId).OnDelete(DeleteBehavior.SetNull);
            payment.HasOne<RegisterDay>().WithMany().HasForeignKey(p => p.DayId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<CardRefund>(refund =>
        {
            refund.ToTable("CardRefunds", table =>
            {
                table.HasCheckConstraint("CK_CardRefunds_Status", "[Status] BETWEEN 1 AND 3");
                table.HasCheckConstraint("CK_CardRefunds_Amount", "[Amount] > 0");
            });
            refund.HasKey(r => r.Id);
            refund.Property(r => r.Id).ValueGeneratedNever();
            refund.Property(r => r.Amount).HasPrecision(9, 2);
            refund.Property(r => r.Status).HasConversion<byte>().HasColumnType("tinyint");
            refund.Property(r => r.FailureCode).HasColumnType("varchar(30)");
            refund.Property(r => r.RequestedByName).HasMaxLength(HistoryEntry.ActorNameMaxLength).IsRequired();
            refund.HasIndex(r => r.OriginalTransactionId).IsUnique().HasDatabaseName("UX_CardRefunds_OriginalTransactionId");
            refund.HasIndex(r => r.CardPaymentId);
            refund.HasOne<RegisterTransaction>().WithMany().HasForeignKey(r => r.OriginalTransactionId).OnDelete(DeleteBehavior.NoAction);
            refund.HasOne<CardPayment>().WithMany().HasForeignKey(r => r.CardPaymentId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<InventoryRun>(run =>
        {
            run.ToTable("InventoryRuns", table => table.HasCheckConstraint(
                "CK_InventoryRuns_BookedHasMovement",
                "([Status] = 3 AND [MovementId] IS NOT NULL AND [BookedAt] IS NOT NULL) OR ([Status] <> 3 AND [MovementId] IS NULL AND [BookedAt] IS NULL)"));
            run.HasKey(r => r.Id);
            run.Property(r => r.Id).ValueGeneratedNever();
            run.Property(r => r.InventoryDate).HasColumnType("date");
            run.Property(r => r.Status).HasConversion<byte>().HasColumnType("tinyint");
            run.Property(r => r.CreatedById).HasMaxLength(InventoryRun.CreatedByIdMaxLength).IsRequired();
            run.Property(r => r.CreatedByName).HasMaxLength(InventoryRun.CreatedByNameMaxLength).IsRequired();
            run.Property(r => r.LastChangedById).HasMaxLength(InventoryRun.CreatedByIdMaxLength).IsRequired();
            run.Property(r => r.LastChangedByName).HasMaxLength(InventoryRun.CreatedByNameMaxLength).IsRequired();
            run.Property(r => r.BookedByName).HasMaxLength(InventoryRun.CreatedByNameMaxLength);
            run.Property(r => r.RowVersion).IsRowVersion();
            run.HasIndex(r => r.LocationId).IsUnique().HasFilter("[Status] <> 3").HasDatabaseName("UX_InventoryRuns_OneUnbookedPerLocation");
            run.HasIndex(r => new { r.Status, r.InventoryDate }).IsDescending(false, true);
            run.HasIndex(r => new { r.LocationId, r.Status, r.InventoryDate }).IsDescending(false, false, true);
            run.HasOne<StockLocation>().WithMany().HasForeignKey(r => r.LocationId).OnDelete(DeleteBehavior.NoAction);
            run.HasOne<StockMovement>().WithMany().HasForeignKey(r => r.MovementId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<InventoryEntry>(entry =>
        {
            entry.ToTable("InventoryEntries", table =>
            {
                table.HasCheckConstraint("CK_InventoryEntries_Quantity", "[Quantity] > 0");
                table.HasCheckConstraint("CK_InventoryEntries_Valuation", "[Valuation] >= 0");
            });
            entry.HasKey(e => e.Id);
            entry.Property(e => e.Id).ValueGeneratedNever();
            entry.Property(e => e.Quantity).HasPrecision(8, 3);
            entry.Property(e => e.Valuation).HasPrecision(7, 2);
            entry.Property(e => e.CreatedById).HasMaxLength(InventoryRun.CreatedByIdMaxLength).IsRequired();
            entry.Property(e => e.CreatedByName).HasMaxLength(InventoryRun.CreatedByNameMaxLength).IsRequired();
            entry.Property(e => e.LastChangedById).HasMaxLength(InventoryRun.CreatedByIdMaxLength).IsRequired();
            entry.Property(e => e.LastChangedByName).HasMaxLength(InventoryRun.CreatedByNameMaxLength).IsRequired();
            entry.Property(e => e.RowVersion).IsRowVersion();
            entry.HasIndex(e => new { e.RunId, e.CreatedAt, e.Id }).IsDescending(false, true, true);
            entry.HasIndex(e => new { e.RunId, e.ArticleId }).IncludeProperties(e => new { e.Quantity, e.Valuation });
            entry.HasIndex(e => new { e.ArticleId, e.IsValuationAdjusted }).IncludeProperties(e => e.RunId);
            entry.HasOne<InventoryRun>().WithMany().HasForeignKey(e => e.RunId).OnDelete(DeleteBehavior.Cascade);
            entry.HasOne<Article>().WithMany().HasForeignKey(e => e.ArticleId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<InventoryBookingLine>(line =>
        {
            line.ToTable("InventoryBookingLines");
            line.HasKey(l => new { l.RunId, l.ArticleId });
            line.Property(l => l.ArticleName).HasMaxLength(InventoryBookingLine.ArticleNameMaxLength).IsRequired();
            line.Property(l => l.ManufacturerNumber).HasMaxLength(InventoryBookingLine.ManufacturerNumberMaxLength);
            line.Property(l => l.VendorName).HasMaxLength(InventoryBookingLine.VendorNameMaxLength).IsRequired();
            line.Property(l => l.CalculationFactor).HasPrecision(3, 2);
            line.Property(l => l.UnitValue).HasPrecision(7, 2);
            line.Property(l => l.ValueBasis).HasConversion<byte>().HasColumnType("tinyint");
            line.Property(l => l.StockBefore).HasPrecision(9, 3);
            line.Property(l => l.Counted).HasPrecision(9, 3);
            line.Property(l => l.CountedValue).HasPrecision(12, 2);
            line.Property(l => l.Change).HasPrecision(9, 3);
            line.Property(l => l.Eans).HasMaxLength(InventoryBookingLine.EansMaxLength).IsUnicode(false).IsRequired().HasDefaultValue("");
            line.HasMany(l => l.Valuations).WithOne().HasForeignKey(v => new { v.RunId, v.ArticleId }).OnDelete(DeleteBehavior.Cascade);
            line.HasOne<InventoryRun>().WithMany().HasForeignKey(l => l.RunId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<InventoryBookingLineValuation>(valuation =>
        {
            valuation.ToTable("InventoryBookingLineValuations");
            valuation.HasKey(v => new { v.RunId, v.ArticleId, v.Position });
            valuation.Property(v => v.UnitValue).HasPrecision(7, 2);
            valuation.Property(v => v.Counted).HasPrecision(9, 3);
            valuation.Property(v => v.CountedValue).HasPrecision(12, 2);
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

        // Point of sale (feature 010). Every foreign key is NO ACTION except Registers -> RegisterStates (data-model.md).
        modelBuilder.Entity<Register>(register =>
        {
            register.ToTable("Registers");
            register.HasKey(r => r.Id);
            register.Property(r => r.Id).ValueGeneratedNever();
            register.Property(r => r.Name).HasMaxLength(Register.NameMaxLength).UseCollation(NameCollation).IsRequired();
            register.Property<string>("NameKey").HasMaxLength(Register.NameMaxLength).HasComputedColumnSql("UPPER([Name])", stored: true).IsRequired();
            register.Property(r => r.RowVersion).IsRowVersion();
            register.HasIndex("NameKey").IsUnique();
            register.HasIndex(r => r.LocationId);
            register.HasIndex(r => r.AccountId);
            register.HasIndex(r => r.CardTerminalId);
            register.HasOne<CardTerminal>().WithMany().HasForeignKey(r => r.CardTerminalId).OnDelete(DeleteBehavior.NoAction);
            register.HasOne<StockLocation>().WithMany().HasForeignKey(r => r.LocationId).OnDelete(DeleteBehavior.NoAction);
            register.HasOne<ProceedsAccount>().WithMany().HasForeignKey(r => r.AccountId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<RegisterState>(state =>
        {
            state.ToTable("RegisterStates", table => table.HasCheckConstraint("CK_RegisterStates_Balance", "[Balance] >= 0"));
            state.HasKey(s => s.RegisterId);
            state.Property(s => s.RegisterId).ValueGeneratedNever();
            state.Property(s => s.Balance).HasPrecision(9, 2);
            state.Property(s => s.TurnoverTotal).HasPrecision(11, 2);
            state.HasOne<Register>().WithOne().HasForeignKey<RegisterState>(s => s.RegisterId).OnDelete(DeleteBehavior.Cascade);
            state.HasOne<RegisterDay>().WithMany().HasForeignKey(s => s.OpenDayId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<RegisterDay>(day =>
        {
            day.ToTable("RegisterDays");
            day.HasKey(d => d.Id);
            day.Property(d => d.Id).ValueGeneratedNever();
            day.Property(d => d.Date).HasColumnType("date");
            day.Property(d => d.OpeningBalance).HasPrecision(9, 2);
            day.Property(d => d.Status).HasConversion<byte>();
            day.HasIndex(d => new { d.RegisterId, d.Date }).IsUnique();
            day.HasOne<Register>().WithMany().HasForeignKey(d => d.RegisterId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<RegisterDayClosing>(closing =>
        {
            closing.ToTable("RegisterDayClosings");
            closing.HasKey(c => c.Id);
            closing.Property(c => c.Id).ValueGeneratedNever();
            closing.Property(c => c.Counted).HasPrecision(9, 2);
            closing.Property(c => c.Expected).HasPrecision(9, 2);
            closing.Property(c => c.Figures).IsRequired();
            closing.Property(c => c.ClosedByName).HasMaxLength(HistoryEntry.ActorNameMaxLength).IsRequired();
            closing.Property(c => c.ReopenedByName).HasMaxLength(HistoryEntry.ActorNameMaxLength);
            closing.HasIndex(c => new { c.RegisterId, c.ClosedAt }).IsDescending(false, true);
            closing.HasIndex(c => c.DayId);
            closing.HasOne<RegisterDay>().WithMany().HasForeignKey(c => c.DayId).OnDelete(DeleteBehavior.NoAction);
            closing.HasOne<Register>().WithMany().HasForeignKey(c => c.RegisterId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<RegisterTransaction>(transaction =>
        {
            transaction.ToTable("RegisterTransactions", table =>
            {
                table.HasCheckConstraint("CK_RegisterTransactions_Kind", "[Kind] BETWEEN 1 AND 4");
                table.HasCheckConstraint("CK_RegisterTransactions_BalanceAfter", "[BalanceAfter] >= 0");
                table.HasCheckConstraint("CK_RegisterTransactions_Amount", "[Amount] <> 0 OR ([Kind] IN (1, 2) AND ([Total] = 0 OR [CardAmount] IS NOT NULL))");
                table.HasCheckConstraint("CK_RegisterTransactions_AmountSign", "([Kind] <> 3 OR [Amount] > 0) AND ([Kind] <> 4 OR [Amount] < 0)");
                table.HasCheckConstraint(
                    "CK_RegisterTransactions_SaleColumns",
                    "([Kind] IN (1, 2) AND [Subtotal] IS NOT NULL AND [Total] IS NOT NULL AND [Total] = [Amount] + ISNULL([CardAmount], 0) AND [TurnoverAfter] IS NOT NULL AND [Reason] IS NULL) " +
                    "OR ([Kind] IN (3, 4) AND [Reason] IS NOT NULL AND [Subtotal] IS NULL AND [DiscountKind] IS NULL AND [DiscountValue] IS NULL AND [DiscountAmount] IS NULL " +
                    "AND [Total] IS NULL AND [PaymentMethod] IS NULL AND [Given] IS NULL AND [Change] IS NULL AND [TurnoverAfter] IS NULL " +
                    "AND [CancelsTransactionId] IS NULL AND [StockMovementId] IS NULL)");
                table.HasCheckConstraint(
                    "CK_RegisterTransactions_Cancels",
                    "([Kind] = 2 AND [CancelsTransactionId] IS NOT NULL) OR ([Kind] <> 2 AND [CancelsTransactionId] IS NULL)");
                table.HasCheckConstraint(
                    "CK_RegisterTransactions_PaymentOnlyOnSales",
                    "[Kind] = 1 OR ([PaymentMethod] IS NULL AND [Given] IS NULL AND [Change] IS NULL)");
                table.HasCheckConstraint("CK_RegisterTransactions_CardAmountKind", "[CardAmount] IS NULL OR [Kind] IN (1, 2)");
                table.HasCheckConstraint(
                    "CK_RegisterTransactions_PaymentMethodCard",
                    "[PaymentMethod] IS NULL OR ([PaymentMethod] = 1 AND [CardAmount] IS NULL) OR ([PaymentMethod] IN (2, 3) AND [CardAmount] IS NOT NULL)");
                // Feature 015: the customer snapshot is complete exactly when a customer is linked, and only sales and cancellations link one.
                table.HasCheckConstraint(
                    "CK_RegisterTransactions_CustomerSnapshot",
                    "([CustomerId] IS NULL AND [CustomerDiscountLevelName] IS NULL AND [CustomerDiscountPercent] IS NULL AND [CustomerDiscountAmount] IS NULL) " +
                    "OR ([CustomerId] IS NOT NULL AND [CustomerDiscountLevelName] IS NOT NULL AND [CustomerDiscountPercent] IS NOT NULL AND [CustomerDiscountAmount] IS NOT NULL)");
                table.HasCheckConstraint("CK_RegisterTransactions_CustomerKind", "[CustomerId] IS NULL OR [Kind] IN (1, 2)");
            });
            transaction.HasKey(t => t.Id);
            transaction.Property(t => t.Id).ValueGeneratedNever();
            transaction.Property(t => t.Kind).HasConversion<byte>();
            transaction.Property(t => t.DiscountKind).HasConversion<byte?>().HasColumnType("tinyint");
            transaction.Property(t => t.PaymentMethod).HasConversion<byte?>().HasColumnType("tinyint");
            transaction.Property(t => t.RecordedByName).HasMaxLength(HistoryEntry.ActorNameMaxLength).IsRequired();
            transaction.Property(t => t.Reason).HasMaxLength(200);
            transaction.Property(t => t.Amount).HasPrecision(9, 2);
            transaction.Property(t => t.BalanceAfter).HasPrecision(9, 2);
            transaction.Property(t => t.Subtotal).HasPrecision(9, 2);
            transaction.Property(t => t.DiscountValue).HasPrecision(9, 2);
            transaction.Property(t => t.DiscountAmount).HasPrecision(9, 2);
            transaction.Property(t => t.Total).HasPrecision(9, 2);
            transaction.Property(t => t.CardAmount).HasPrecision(9, 2);
            transaction.Property(t => t.Given).HasPrecision(9, 2);
            transaction.Property(t => t.Change).HasPrecision(9, 2);
            transaction.Property(t => t.TurnoverAfter).HasPrecision(11, 2);
            transaction.Property(t => t.CustomerDiscountLevelName).HasMaxLength(DiscountLevel.NameMaxLength);
            transaction.Property(t => t.CustomerDiscountPercent).HasPrecision(5, 2);
            transaction.Property(t => t.CustomerDiscountAmount).HasPrecision(9, 2);
            transaction.HasIndex(t => new { t.RegisterId, t.Number }).IsUnique();
            transaction.HasIndex(t => new { t.DayId, t.Number }).IsDescending(false, true)
                .IncludeProperties(t => new { t.Kind, t.Amount, t.RecordedAt });
            transaction.HasIndex(t => t.CancelsTransactionId).IsUnique().HasFilter("[CancelsTransactionId] IS NOT NULL");
            transaction.HasIndex(t => t.StockMovementId);
            transaction.HasIndex(t => t.CardPaymentId).IsUnique().HasFilter("[CardPaymentId] IS NOT NULL");
            transaction.HasIndex(t => t.CardRefundId).IsUnique().HasFilter("[CardRefundId] IS NOT NULL");
            transaction.HasIndex(t => new { t.CustomerId, t.RecordedAt }).IsDescending(false, true);
            transaction.HasOne<Register>().WithMany().HasForeignKey(t => t.RegisterId).OnDelete(DeleteBehavior.NoAction);
            transaction.HasOne<RegisterDay>().WithMany().HasForeignKey(t => t.DayId).OnDelete(DeleteBehavior.NoAction);
            transaction.HasOne<RegisterTransaction>().WithMany().HasForeignKey(t => t.CancelsTransactionId).OnDelete(DeleteBehavior.NoAction);
            transaction.HasOne<StockMovement>().WithMany().HasForeignKey(t => t.StockMovementId).OnDelete(DeleteBehavior.NoAction);
            transaction.HasOne<CardPayment>().WithMany().HasForeignKey(t => t.CardPaymentId).OnDelete(DeleteBehavior.NoAction);
            transaction.HasOne<CardRefund>().WithMany().HasForeignKey(t => t.CardRefundId).OnDelete(DeleteBehavior.NoAction);
            transaction.HasOne<Customer>().WithMany().HasForeignKey(t => t.CustomerId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<RegisterSaleLine>(line =>
        {
            line.ToTable("RegisterSaleLines", table =>
            {
                table.HasCheckConstraint("CK_RegisterSaleLines_Count", "[Count] <> 0");
                // Feature 015. No "Source = 0 <=> LineDiscount = 0": a percentage that rounds to 0.00 and an explicit removal are Source 1 with 0.
                table.HasCheckConstraint("CK_RegisterSaleLines_DiscountSource", "[LineDiscountSource] BETWEEN 0 AND 2");
                table.HasCheckConstraint("CK_RegisterSaleLines_NoDiscount", "[LineDiscountSource] <> 0 OR ([LineDiscount] = 0 AND [LineDiscountPercent] IS NULL)");
                table.HasCheckConstraint("CK_RegisterSaleLines_CustomerPercent", "[LineDiscountSource] <> 2 OR [LineDiscountPercent] IS NOT NULL");
            });
            line.HasKey(l => new { l.TransactionId, l.Position });
            line.Property(l => l.ArticleName).HasMaxLength(200).IsRequired();
            line.Property(l => l.Ean).HasColumnType("char(13)");
            line.Property(l => l.Count).HasPrecision(5, 1);
            line.Property(l => l.UnitPrice).HasPrecision(9, 2);
            line.Property(l => l.LineDiscount).HasPrecision(9, 2);
            line.Property(l => l.DistributedDiscount).HasPrecision(9, 2);
            line.Property(l => l.LineTotal).HasPrecision(9, 2);
            line.Property(l => l.TaxRate).HasPrecision(5, 2);
            line.Property(l => l.LineDiscountPercent).HasPrecision(5, 2);
            line.Property(l => l.LineDiscountSource).HasConversion<byte>().HasDefaultValue(LineDiscountSource.None);
            line.Property(l => l.CustomerDiscountEligible).HasDefaultValue(true);
            line.HasIndex(l => l.ArticleId);
            line.HasIndex(l => l.TaxRateId);
            line.HasIndex(l => l.AccountId);
            line.HasOne<RegisterTransaction>().WithMany().HasForeignKey(l => l.TransactionId).OnDelete(DeleteBehavior.NoAction);
            line.HasOne<Article>().WithMany().HasForeignKey(l => l.ArticleId).OnDelete(DeleteBehavior.NoAction);
            line.HasOne<TaxRate>().WithMany().HasForeignKey(l => l.TaxRateId).OnDelete(DeleteBehavior.NoAction);
            line.HasOne<ProceedsAccount>().WithMany().HasForeignKey(l => l.AccountId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<RegisterSaleTaxTotal>(total =>
        {
            total.ToTable("RegisterSaleTaxTotals");
            total.HasKey(t => new { t.TransactionId, t.TaxRateId });
            total.Property(t => t.TaxRate).HasPrecision(5, 2);
            total.Property(t => t.Gross).HasPrecision(9, 2);
            total.Property(t => t.Net).HasPrecision(9, 2);
            total.Property(t => t.Tax).HasPrecision(9, 2);
            total.HasIndex(t => t.TaxRateId);
            total.HasOne<RegisterTransaction>().WithMany().HasForeignKey(t => t.TransactionId).OnDelete(DeleteBehavior.NoAction);
            total.HasOne<TaxRate>().WithMany().HasForeignKey(t => t.TaxRateId).OnDelete(DeleteBehavior.NoAction);
        });

        // Customer management (feature 015). The migration makes both sequences NO CACHE (EF has no API for it): a restart must not skip numbers.
        modelBuilder.HasSequence<int>("CustomerCardCounter").StartsAt(0).IncrementsBy(1).HasMin(0).HasMax(CustomerCards.MaxCounter).IsCyclic(false);
        modelBuilder.HasSequence<int>("CustomerNumbers").StartsAt(1).IncrementsBy(1).HasMin(1).IsCyclic(false);

        modelBuilder.Entity<DiscountLevel>(level =>
        {
            level.ToTable("DiscountLevels", table => table.HasCheckConstraint("CK_DiscountLevels_Percent", "[Percent] BETWEEN 0 AND 100"));
            level.HasKey(l => l.Id);
            level.Property(l => l.Id).ValueGeneratedNever();
            level.Property(l => l.Name).HasMaxLength(DiscountLevel.NameMaxLength).UseCollation(NameCollation).IsRequired();
            level.Property(l => l.Percent).HasPrecision(5, 2);
            level.Property(l => l.RowVersion).IsRowVersion();
            level.HasIndex(l => l.Name).IsUnique();
            level.HasIndex(l => l.IsDefault).IsUnique().HasFilter("[IsDefault] = 1").HasDatabaseName("UX_DiscountLevels_OneDefault");
        });

        modelBuilder.Entity<Customer>(customer =>
        {
            customer.ToTable("Customers", table =>
            {
                table.HasCheckConstraint("CK_Customers_Status", "[Status] BETWEEN 1 AND 3");
                table.HasCheckConstraint(
                    "CK_Customers_Anonymised",
                    "([Status] = 3 AND [FirstName] IS NULL AND [LastName] IS NULL AND [CardEan] IS NULL) " +
                    "OR ([Status] <> 3 AND [FirstName] IS NOT NULL AND [LastName] IS NOT NULL AND [CardEan] IS NOT NULL)");
                table.HasCheckConstraint("CK_Customers_Plz", "[Plz] IS NULL OR [Plz] LIKE '[1-9][0-9][0-9][0-9]'");
            });
            customer.HasKey(c => c.Id);
            customer.Property(c => c.Id).ValueGeneratedNever();
            customer.Property(c => c.Number).ValueGeneratedNever();
            customer.Property(c => c.Status).HasConversion<byte>();
            customer.Property(c => c.FirstName).HasMaxLength(Customer.NameMaxLength).UseCollation(NameCollation);
            customer.Property(c => c.LastName).HasMaxLength(Customer.NameMaxLength).UseCollation(NameCollation);
            customer.Property(c => c.Street).HasMaxLength(Customer.StreetMaxLength).UseCollation(NameCollation);
            customer.Property(c => c.HouseNumber).HasMaxLength(Customer.HouseNumberMaxLength).UseCollation(NameCollation);
            customer.Property(c => c.Plz).HasColumnType("char(4)");
            customer.Property(c => c.Place).HasMaxLength(Customer.PlaceMaxLength).UseCollation(NameCollation);
            customer.Property(c => c.Email).HasMaxLength(Customer.EmailMaxLength).UseCollation(NameCollation);
            customer.Property(c => c.Phone).HasMaxLength(Customer.PhoneMaxLength);
            customer.Property(c => c.CardEan).HasColumnType("char(13)");
            customer.Property(c => c.RowVersion).IsRowVersion();
            customer.HasIndex(c => c.Number).IsUnique();
            customer.HasIndex(c => new { c.Status, c.LastName, c.FirstName });
            customer.HasIndex(c => new { c.Status, c.LastSaleAt });
            customer.HasIndex(c => new { c.Status, c.CreatedAt });
            customer.HasIndex(c => c.Plz);
            customer.HasIndex(c => c.CardEan).IsUnique().HasFilter("[CardEan] IS NOT NULL").HasDatabaseName("UX_Customers_CardEan");
            customer.HasOne<DiscountLevel>().WithMany().HasForeignKey(c => c.DiscountLevelId).OnDelete(DeleteBehavior.NoAction);
        });

        // Every card number ever issued; deliberately no foreign key to Customers: the row outlives the customer and keeps the number blocked.
        modelBuilder.Entity<CustomerCardNumber>(card =>
        {
            card.ToTable("CustomerCardNumbers", table =>
            {
                table.HasCheckConstraint("CK_CustomerCardNumbers_Ean", "[Ean] LIKE '2147391[0-9][0-9][0-9][0-9][0-9][0-9]'");
                table.HasCheckConstraint("CK_CustomerCardNumbers_Origin", "[Origin] BETWEEN 1 AND 2");
            });
            card.HasKey(c => c.Ean);
            card.Property(c => c.Ean).HasColumnType("char(13)").ValueGeneratedNever();
            card.Property(c => c.Origin).HasConversion<byte>();
            card.HasIndex(c => c.CustomerId);
        });
    }
}
