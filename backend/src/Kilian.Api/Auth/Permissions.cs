namespace Kilian.Api.Auth;

/// <summary>
/// Code-defined permissions (research R4). <c>Admin</c> has every permission; <c>User</c> only those in <see cref="UserGrants"/>.
/// A new feature adds a constant here, to <see cref="All"/>, and to <see cref="UserGrants"/> when Users should have it.
/// </summary>
public static class Permissions
{
    public const string StartView = "sections.start.view";
    public const string ArticlesSectionView = "sections.articles.view";
    public const string ArticlesView = "articles.view";
    public const string ArticlesEdit = "articles.edit";
    public const string ArticlesDelete = "articles.delete";
    public const string AdminView = "sections.admin.view";
    public const string VendorsView = "vendors.view";
    public const string VendorsManage = "vendors.manage";

    public const string TaxRatesView = "taxRates.view";
    public const string TaxRatesManage = "taxRates.manage";
    public const string ProceedsAccountsView = "proceedsAccounts.view";
    public const string ProceedsAccountsManage = "proceedsAccounts.manage";
    public const string CategoriesView = "categories.view";
    public const string CategoriesManage = "categories.manage";

    public const string StockLocationsView = "stockLocations.view";
    public const string StockLocationsManage = "stockLocations.manage";
    public const string MovementReasonsView = "movementReasons.view";
    public const string MovementReasonsManage = "movementReasons.manage";
    public const string StockMovementsView = "stockMovements.view";
    public const string StockMovementsEdit = "stockMovements.edit";

    public const string LabelsPrint = "labels.print";
    public const string InventorySectionView = "sections.inventory.view";
    public const string InventoryView = "inventory.view";
    public const string InventoryCount = "inventory.count";
    public const string InventoryManage = "inventory.manage";

    public const string PosSectionView = "sections.pos.view";
    public const string PosSell = "pos.sell";
    public const string RegistersView = "registers.view";
    public const string RegistersManage = "registers.manage";

    public const string PrintersView = "printers.view";
    public const string PrintersQueueClear = "printers.queue.clear";
    public const string PrintersManage = "printers.manage";

    public const string CardTerminalsView = "cardTerminals.view";
    public const string CardTerminalsManage = "cardTerminals.manage";
    public const string CardTerminalsPinView = "cardTerminals.pin.view";
    public const string CompanyProfileManage = "companyProfile.manage";
    public const string FiscalManage = "fiscal.manage";

    public const string CustomersSectionView = "sections.customers.view";
    public const string CustomersView = "customers.view";
    public const string CustomersEdit = "customers.edit";
    public const string CustomersManage = "customers.manage";
    public const string DiscountLevelsView = "discountLevels.view";
    public const string DiscountLevelsManage = "discountLevels.manage";

    public static readonly IReadOnlyList<string> All =
    [
        StartView, ArticlesSectionView, ArticlesView, ArticlesEdit, ArticlesDelete, AdminView, VendorsView, VendorsManage,
        TaxRatesView, TaxRatesManage, ProceedsAccountsView, ProceedsAccountsManage, CategoriesView, CategoriesManage,
        StockLocationsView, StockLocationsManage, MovementReasonsView, MovementReasonsManage, StockMovementsView, StockMovementsEdit,
        LabelsPrint,
        InventorySectionView, InventoryView, InventoryCount, InventoryManage,
        PosSectionView, PosSell, RegistersView, RegistersManage,
        PrintersView, PrintersQueueClear, PrintersManage,
        CardTerminalsView, CardTerminalsManage, CardTerminalsPinView,
        CustomersSectionView, CustomersView, CustomersEdit, CustomersManage, DiscountLevelsView, DiscountLevelsManage,
        CompanyProfileManage, FiscalManage,
    ];

    public static readonly IReadOnlyList<string> UserGrants =
        [
            StartView, ArticlesSectionView, ArticlesView, ArticlesEdit, VendorsView, TaxRatesView, ProceedsAccountsView, CategoriesView,
            StockLocationsView, MovementReasonsView, StockMovementsView, StockMovementsEdit, LabelsPrint,
            InventorySectionView, InventoryView, InventoryCount,
            PosSectionView, PosSell, RegistersView,
            PrintersView, PrintersQueueClear,
            CardTerminalsView,
            CustomersSectionView, CustomersView, CustomersEdit, DiscountLevelsView,
        ];

    /// <summary><c>has(user, p) = role == Admin || (role == User &amp;&amp; p ∈ UserGrants)</c>.</summary>
    public static bool Has(string? role, string permission) =>
        role == Roles.Admin || (role == Roles.User && UserGrants.Contains(permission));

    /// <summary>The effective permissions of a role; empty for no role.</summary>
    public static IReadOnlyList<string> For(string? role) => role switch
    {
        Roles.Admin => All,
        Roles.User => UserGrants,
        _ => [],
    };
}
