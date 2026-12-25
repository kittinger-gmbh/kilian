using Kilian.Api.Articles;
using Kilian.Api.CardTerminals;
using Kilian.Api.Categories;
using Kilian.Api.Company;
using Kilian.Api.Customers;
using Kilian.Api.DiscountLevels;
using Kilian.Api.Fiscal;
using Kilian.Api.History;
using Kilian.Api.Inventory;
using Kilian.Api.Labels;
using Kilian.Api.MovementReasons;
using Kilian.Api.Pos;
using Kilian.Api.Printers;
using Kilian.Api.ProceedsAccounts;
using Kilian.Api.Receipts;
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

    public DbSet<PrintJob> PrintJobs => Set<PrintJob>();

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

    public DbSet<RegisterFiscalState> RegisterFiscalStates => Set<RegisterFiscalState>();

    public DbSet<FiscalReceipt> FiscalReceipts => Set<FiscalReceipt>();

    public DbSet<FiscalRequest> FiscalRequests => Set<FiscalRequest>();

    public DbSet<FiscalOutage> FiscalOutages => Set<FiscalOutage>();

    public DbSet<FiscalSettings> FiscalSettings => Set<FiscalSettings>();

    public DbSet<FiscalExport> FiscalExports => Set<FiscalExport>();

    public DbSet<FiscalConnectionState> FiscalConnectionStates => Set<FiscalConnectionState>();

    public DbSet<CompanyProfile> CompanyProfile => Set<CompanyProfile>();

    public DbSet<CompanyProfileVersion> CompanyProfileVersions => Set<CompanyProfileVersion>();

    public DbSet<ReceiptPrint> ReceiptPrints => Set<ReceiptPrint>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // The migration makes this sequence NO CACHE (EF has no API for it): a restart must not leave large gaps, and the order must be
        // strictly increasing (gaps after a rollback are harmless).
        modelBuilder.HasSequence<long>("ArticleEanOrder").StartsAt(1).IncrementsBy(1).IsCyclic(false);

        modelBuilder.HasSequence<int>("CustomEanNumbers").StartsAt(0).IncrementsBy(1).HasMin(0).HasMax(99999).IsCyclic(false);

        // Customer management (feature 015). The migration makes both sequences NO CACHE (EF has no API for it): a restart must not skip numbers.
        modelBuilder.HasSequence<int>("CustomerCardCounter").StartsAt(0).IncrementsBy(1).HasMin(0).HasMax(CustomerCards.MaxCounter).IsCyclic(false);
        modelBuilder.HasSequence<int>("CustomerNumbers").StartsAt(1).IncrementsBy(1).HasMin(1).IsCyclic(false);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(KilianDbContext).Assembly);
    }
}

