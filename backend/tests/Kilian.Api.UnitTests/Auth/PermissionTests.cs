using Kilian.Api.Auth;

namespace Kilian.Api.UnitTests.Auth;

public sealed class PermissionTests
{
    [Theory]
    [InlineData("sections.start.view")]
    [InlineData("sections.articles.view")]
    [InlineData("sections.admin.view")]
    [InlineData("vendors.view")]
    [InlineData("vendors.manage")]
    [InlineData("taxRates.view")]
    [InlineData("taxRates.manage")]
    [InlineData("proceedsAccounts.view")]
    [InlineData("proceedsAccounts.manage")]
    [InlineData("categories.view")]
    [InlineData("categories.manage")]
    [InlineData("articles.view")]
    [InlineData("articles.edit")]
    [InlineData("articles.delete")]
    [InlineData("sections.future.view")]
    [InlineData("sections.inventory.view")]
    [InlineData("inventory.view")]
    [InlineData("inventory.count")]
    [InlineData("inventory.manage")]
    public void Admin_HasEveryPermission(string permission) =>
        Assert.True(Permissions.Has(Roles.Admin, permission));

    [Fact]
    public void User_HasOnlyTheGrantedPermission()
    {
        Assert.True(Permissions.Has(Roles.User, Permissions.StartView));
        Assert.True(Permissions.Has(Roles.User, "sections.articles.view"));
        Assert.False(Permissions.Has(Roles.User, Permissions.AdminView));
        Assert.False(Permissions.Has(Roles.User, "sections.future.view"));
    }

    [Fact]
    public void User_CanViewVendorsButNotManageThem()
    {
        Assert.True(Permissions.Has(Roles.User, Permissions.VendorsView));
        Assert.False(Permissions.Has(Roles.User, Permissions.VendorsManage));
    }

    [Theory]
    [InlineData("sections.start.view")]
    [InlineData("sections.admin.view")]
    [InlineData("vendors.view")]
    [InlineData("vendors.manage")]
    [InlineData("taxRates.view")]
    [InlineData("taxRates.manage")]
    [InlineData("proceedsAccounts.view")]
    [InlineData("proceedsAccounts.manage")]
    [InlineData("categories.view")]
    [InlineData("categories.manage")]
    [InlineData("sections.articles.view")]
    [InlineData("articles.view")]
    [InlineData("articles.edit")]
    [InlineData("articles.delete")]
    public void NoRole_HasNothing(string permission) =>
        Assert.False(Permissions.Has(null, permission));

    [Theory]
    [InlineData("sections.articles.view")]
    [InlineData("articles.view")]
    [InlineData("articles.edit")]
    public void User_CanMaintainArticles(string permission) =>
        Assert.True(Permissions.Has(Roles.User, permission));

    [Fact]
    public void User_CannotDeleteArticles()
    {
        Assert.False(Permissions.Has(Roles.User, "articles.delete"));
        Assert.True(Permissions.Has(Roles.Admin, "articles.delete"));
    }

    [Fact]
    public void ArticlePermissions_AreInAll()
    {
        Assert.Contains("articles.view", Permissions.All);
        Assert.Contains("articles.edit", Permissions.All);
        Assert.Contains("articles.delete", Permissions.All);
    }

    [Theory]
    [InlineData("taxRates.view")]
    [InlineData("proceedsAccounts.view")]
    [InlineData("categories.view")]
    public void User_CanViewTheMasterDataKinds(string permission) =>
        Assert.True(Permissions.Has(Roles.User, permission));

    [Theory]
    [InlineData("taxRates.manage")]
    [InlineData("proceedsAccounts.manage")]
    [InlineData("categories.manage")]
    public void User_CannotManageTheMasterDataKinds(string permission) =>
        Assert.False(Permissions.Has(Roles.User, permission));

    [Fact]
    public void MasterDataPermissionConstants_HaveTheDocumentedValues()
    {
        Assert.Equal("taxRates.view", Permissions.TaxRatesView);
        Assert.Equal("taxRates.manage", Permissions.TaxRatesManage);
        Assert.Equal("proceedsAccounts.view", Permissions.ProceedsAccountsView);
        Assert.Equal("proceedsAccounts.manage", Permissions.ProceedsAccountsManage);
        Assert.Equal("categories.view", Permissions.CategoriesView);
        Assert.Equal("categories.manage", Permissions.CategoriesManage);
    }

    [Fact]
    public void ArticlePermissionConstants_HaveTheDocumentedValues()
    {
        Assert.Equal("sections.articles.view", Permissions.ArticlesSectionView);
        Assert.Equal("articles.view", Permissions.ArticlesView);
        Assert.Equal("articles.edit", Permissions.ArticlesEdit);
        Assert.Equal("articles.delete", Permissions.ArticlesDelete);
    }

    [Fact]
    public void VendorPermissionConstants_HaveTheDocumentedValues()
    {
        Assert.Equal("vendors.view", Permissions.VendorsView);
        Assert.Equal("vendors.manage", Permissions.VendorsManage);
    }

    [Theory]
    [InlineData("stockLocations.view")]
    [InlineData("movementReasons.view")]
    [InlineData("stockMovements.view")]
    [InlineData("stockMovements.edit")]
    public void User_CanViewAndEditStockmovements(string permission) =>
        Assert.True(Permissions.Has(Roles.User, permission));

    [Theory]
    [InlineData("stockLocations.manage")]
    [InlineData("movementReasons.manage")]
    public void User_CannotManageStockMasterData(string permission) =>
        Assert.False(Permissions.Has(Roles.User, permission));

    [Theory]
    [InlineData("stockLocations.view")]
    [InlineData("stockLocations.manage")]
    [InlineData("movementReasons.view")]
    [InlineData("movementReasons.manage")]
    [InlineData("stockMovements.view")]
    [InlineData("stockMovements.edit")]
    public void NoRole_HasNoStockPermissions(string permission) =>
        Assert.False(Permissions.Has(null, permission));

    [Theory]
    [InlineData("stockLocations.view")]
    [InlineData("stockLocations.manage")]
    [InlineData("movementReasons.view")]
    [InlineData("movementReasons.manage")]
    [InlineData("stockMovements.view")]
    [InlineData("stockMovements.edit")]
    public void Admin_HasStockPermissions(string permission) =>
        Assert.True(Permissions.Has(Roles.Admin, permission));

    [Fact]
    public void StockPermissionConstants_HaveTheDocumentedValues()
    {
        Assert.Equal("stockLocations.view", Permissions.StockLocationsView);
        Assert.Equal("stockLocations.manage", Permissions.StockLocationsManage);
        Assert.Equal("movementReasons.view", Permissions.MovementReasonsView);
        Assert.Equal("movementReasons.manage", Permissions.MovementReasonsManage);
        Assert.Equal("stockMovements.view", Permissions.StockMovementsView);
        Assert.Equal("stockMovements.edit", Permissions.StockMovementsEdit);
    }

    [Fact]
    public void StockPermissions_AreInAll()
    {
        Assert.Contains(Permissions.StockLocationsView, Permissions.All);
        Assert.Contains(Permissions.StockLocationsManage, Permissions.All);
        Assert.Contains(Permissions.MovementReasonsView, Permissions.All);
        Assert.Contains(Permissions.MovementReasonsManage, Permissions.All);
        Assert.Contains(Permissions.StockMovementsView, Permissions.All);
        Assert.Contains(Permissions.StockMovementsEdit, Permissions.All);
    }

    [Fact]
    public void EffectivePermissions_PerRole()
    {
        Assert.Equal(
            [
                "articles.edit",
                "articles.view",
                "cardTerminals.view",
                "categories.view",
                "customers.edit",
                "customers.view",
                "discountLevels.view",
                "inventory.count",
                "inventory.view",
                "labels.print",
                "movementReasons.view",
                "pos.sell",
                "printers.queue.clear",
                "printers.view",
                "proceedsAccounts.view",
                "registers.view",
                "sections.articles.view",
                "sections.customers.view",
                "sections.inventory.view",
                "sections.pos.view",
                "sections.start.view",
                "stockLocations.view",
                "stockMovements.edit",
                "stockMovements.view",
                "taxRates.view",
                "vendors.view",
            ],
            Permissions.For(Roles.User).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(
            [
                "articles.delete",
                "articles.edit",
                "articles.view",
                "cardTerminals.manage",
                "cardTerminals.pin.view",
                "cardTerminals.view",
                "categories.manage",
                "categories.view",
                "companyProfile.manage",
                "customers.edit",
                "customers.manage",
                "customers.view",
                "discountLevels.manage",
                "discountLevels.view",
                "fiscal.manage",
                "inventory.count",
                "inventory.manage",
                "inventory.view",
                "labels.print",
                "movementReasons.manage",
                "movementReasons.view",
                "pos.sell",
                "printers.manage",
                "printers.queue.clear",
                "printers.view",
                "proceedsAccounts.manage",
                "proceedsAccounts.view",
                "registers.manage",
                "registers.view",
                "sections.admin.view",
                "sections.articles.view",
                "sections.customers.view",
                "sections.inventory.view",
                "sections.pos.view",
                "sections.start.view",
                "stockLocations.manage",
                "stockLocations.view",
                "stockMovements.edit",
                "stockMovements.view",
                "taxRates.manage",
                "taxRates.view",
                "vendors.manage",
                "vendors.view",
            ],
            Permissions.For(Roles.Admin).Order(StringComparer.Ordinal).ToArray());
        Assert.Empty(Permissions.For(null));
    }

    [Theory]
    [InlineData(Roles.User)]
    [InlineData(Roles.Admin)]
    public void LabelsPrint_IsGrantedToUserAndAdmin(string role) =>
        Assert.True(Permissions.Has(role, "labels.print"));

    [Fact]
    public void LabelsPrint_IsDeniedWithoutRole() =>
        Assert.False(Permissions.Has(null, "labels.print"));

    [Fact]
    public void LabelsPrint_IsContainedInAll()
    {
        Assert.Contains("labels.print", Permissions.All);
        Assert.Contains("labels.print", Permissions.UserGrants);
    }

    [Theory]
    [InlineData("sections.inventory.view")]
    [InlineData("inventory.view")]
    [InlineData("inventory.count")]
    public void User_CanCountInventory(string permission) =>
        Assert.True(Permissions.Has(Roles.User, permission));

    [Fact]
    public void User_CannotManageInventory()
    {
        Assert.False(Permissions.Has(Roles.User, "inventory.manage"));
        Assert.True(Permissions.Has(Roles.Admin, "inventory.manage"));
    }

    [Theory]
    [InlineData("sections.inventory.view")]
    [InlineData("inventory.view")]
    [InlineData("inventory.count")]
    [InlineData("inventory.manage")]
    public void NoRole_HasNoInventoryPermissions(string permission) =>
        Assert.False(Permissions.Has(null, permission));

    [Fact]
    public void InventoryPermissionConstants_HaveTheDocumentedValues()
    {
        Assert.Equal("sections.inventory.view", Permissions.InventorySectionView);
        Assert.Equal("inventory.view", Permissions.InventoryView);
        Assert.Equal("inventory.count", Permissions.InventoryCount);
        Assert.Equal("inventory.manage", Permissions.InventoryManage);
    }

    [Fact]
    public void InventoryPermissions_AreInAll()
    {
        Assert.Contains(Permissions.InventorySectionView, Permissions.All);
        Assert.Contains(Permissions.InventoryView, Permissions.All);
        Assert.Contains(Permissions.InventoryCount, Permissions.All);
        Assert.Contains(Permissions.InventoryManage, Permissions.All);
    }

    [Theory]
    [InlineData("sections.pos.view")]
    [InlineData("pos.sell")]
    [InlineData("registers.view")]
    [InlineData("registers.manage")]
    public void Admin_HasPointOfSalePermissions(string permission) =>
        Assert.True(Permissions.Has(Roles.Admin, permission));

    [Theory]
    [InlineData("sections.pos.view")]
    [InlineData("pos.sell")]
    [InlineData("registers.view")]
    public void User_CanSellAndViewRegisters(string permission) =>
        Assert.True(Permissions.Has(Roles.User, permission));

    [Fact]
    public void User_CannotManageRegisters()
    {
        Assert.False(Permissions.Has(Roles.User, Permissions.RegistersManage));
        Assert.True(Permissions.Has(Roles.Admin, Permissions.RegistersManage));
    }

    [Theory]
    [InlineData("sections.pos.view")]
    [InlineData("pos.sell")]
    [InlineData("registers.view")]
    [InlineData("registers.manage")]
    public void NoRole_HasNoPointOfSalePermissions(string permission) =>
        Assert.False(Permissions.Has(null, permission));

    [Fact]
    public void UnknownPermission_IsDeniedForEveryRole()
    {
        Assert.False(Permissions.Has(Roles.User, "pos.refund"));
        Assert.False(Permissions.Has(null, "pos.refund"));
    }

    [Fact]
    public void PointOfSalePermissionConstants_HaveTheDocumentedValues()
    {
        Assert.Equal("sections.pos.view", Permissions.PosSectionView);
        Assert.Equal("pos.sell", Permissions.PosSell);
        Assert.Equal("registers.view", Permissions.RegistersView);
        Assert.Equal("registers.manage", Permissions.RegistersManage);
    }

    [Fact]
    public void PointOfSalePermissions_AreInAll()
    {
        Assert.Contains(Permissions.PosSectionView, Permissions.All);
        Assert.Contains(Permissions.PosSell, Permissions.All);
        Assert.Contains(Permissions.RegistersView, Permissions.All);
        Assert.Contains(Permissions.RegistersManage, Permissions.All);
    }

    [Theory]
    [InlineData("printers.view")]
    [InlineData("printers.queue.clear")]
    public void User_CanViewPrintersAndClearTheirQueue(string permission) =>
        Assert.True(Permissions.Has(Roles.User, permission));

    [Fact]
    public void User_CannotManagePrinters()
    {
        Assert.False(Permissions.Has(Roles.User, "printers.manage"));
        Assert.True(Permissions.Has(Roles.Admin, "printers.manage"));
    }

    [Theory]
    [InlineData("printers.view")]
    [InlineData("printers.queue.clear")]
    [InlineData("printers.manage")]
    public void NoRole_HasNoPrinterPermissions(string permission) =>
        Assert.False(Permissions.Has(null, permission));

    [Theory]
    [InlineData("printers.view")]
    [InlineData("printers.queue.clear")]
    [InlineData("printers.manage")]
    public void Admin_HasEveryPrinterPermission(string permission) =>
        Assert.True(Permissions.Has(Roles.Admin, permission));

    [Fact]
    public void PrinterPermissions_AreInAll()
    {
        Assert.Contains("printers.view", Permissions.All);
        Assert.Contains("printers.queue.clear", Permissions.All);
        Assert.Contains("printers.manage", Permissions.All);
    }

    [Fact]
    public void PrinterPermissions_AreGrantedToUserOnlyWhereSpecified()
    {
        Assert.Contains("printers.view", Permissions.UserGrants);
        Assert.Contains("printers.queue.clear", Permissions.UserGrants);
        Assert.DoesNotContain("printers.manage", Permissions.UserGrants);
    }

    [Fact]
    public void PrinterPermissionConstants_HaveTheDocumentedValues()
    {
        Assert.Equal("printers.view", Permissions.PrintersView);
        Assert.Equal("printers.queue.clear", Permissions.PrintersQueueClear);
        Assert.Equal("printers.manage", Permissions.PrintersManage);
    }

    [Theory]
    [InlineData("cardTerminals.view")]
    [InlineData("cardTerminals.manage")]
    [InlineData("cardTerminals.pin.view")]
    public void Admin_HasEveryCardTerminalPermission(string permission) =>
        Assert.True(Permissions.Has(Roles.Admin, permission));

    [Fact]
    public void User_CanViewCardTerminalsButNeitherManageThemNorSeeThePin()
    {
        Assert.True(Permissions.Has(Roles.User, "cardTerminals.view"));
        Assert.False(Permissions.Has(Roles.User, "cardTerminals.manage"));
        Assert.False(Permissions.Has(Roles.User, "cardTerminals.pin.view"));
    }

    [Theory]
    [InlineData("cardTerminals.view")]
    [InlineData("cardTerminals.manage")]
    [InlineData("cardTerminals.pin.view")]
    public void NoRole_HasNoCardTerminalPermission(string permission) =>
        Assert.False(Permissions.Has(null, permission));

    [Fact]
    public void CardTerminalPermissions_AreInAllAndOnlyViewIsGrantedToUsers()
    {
        Assert.Contains("cardTerminals.view", Permissions.All);
        Assert.Contains("cardTerminals.manage", Permissions.All);
        Assert.Contains("cardTerminals.pin.view", Permissions.All);
        Assert.Contains("cardTerminals.view", Permissions.UserGrants);
        Assert.DoesNotContain("cardTerminals.manage", Permissions.UserGrants);
        Assert.DoesNotContain("cardTerminals.pin.view", Permissions.UserGrants);
    }

    [Theory]
    [InlineData("sections.customers.view")]
    [InlineData("customers.view")]
    [InlineData("customers.edit")]
    [InlineData("customers.manage")]
    [InlineData("discountLevels.view")]
    [InlineData("discountLevels.manage")]
    public void Admin_HasEveryCustomerPermission(string permission) =>
        Assert.True(Permissions.Has(Roles.Admin, permission));

    [Theory]
    [InlineData("sections.customers.view")]
    [InlineData("customers.view")]
    [InlineData("customers.edit")]
    [InlineData("discountLevels.view")]
    public void User_CanMaintainCustomersAndViewDiscountLevels(string permission) =>
        Assert.True(Permissions.Has(Roles.User, permission));

    [Fact]
    public void User_CannotManageCustomerRetentionOrDiscountLevels()
    {
        Assert.False(Permissions.Has(Roles.User, "customers.manage"));
        Assert.False(Permissions.Has(Roles.User, "discountLevels.manage"));
    }

    [Theory]
    [InlineData("sections.customers.view")]
    [InlineData("customers.view")]
    [InlineData("customers.edit")]
    [InlineData("customers.manage")]
    [InlineData("discountLevels.view")]
    [InlineData("discountLevels.manage")]
    public void NoRole_HasNoCustomerPermission(string permission) =>
        Assert.False(Permissions.Has(null, permission));

    [Fact]
    public void CustomerPermissionConstants_HaveTheDocumentedValues()
    {
        Assert.Equal("sections.customers.view", Permissions.CustomersSectionView);
        Assert.Equal("customers.view", Permissions.CustomersView);
        Assert.Equal("customers.edit", Permissions.CustomersEdit);
        Assert.Equal("customers.manage", Permissions.CustomersManage);
        Assert.Equal("discountLevels.view", Permissions.DiscountLevelsView);
        Assert.Equal("discountLevels.manage", Permissions.DiscountLevelsManage);
    }

    [Fact]
    public void CustomerPermissions_AreInAll()
    {
        Assert.Contains(Permissions.CustomersSectionView, Permissions.All);
        Assert.Contains(Permissions.CustomersView, Permissions.All);
        Assert.Contains(Permissions.CustomersEdit, Permissions.All);
        Assert.Contains(Permissions.CustomersManage, Permissions.All);
        Assert.Contains(Permissions.DiscountLevelsView, Permissions.All);
        Assert.Contains(Permissions.DiscountLevelsManage, Permissions.All);
    }
}
