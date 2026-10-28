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
    [InlineData("sections.future.view")]
    public void Admin_HasEveryPermission(string permission) =>
        Assert.True(Permissions.Has(Roles.Admin, permission));

    [Fact]
    public void User_HasOnlyTheGrantedPermission()
    {
        Assert.True(Permissions.Has(Roles.User, Permissions.StartView));
        Assert.False(Permissions.Has(Roles.User, Permissions.ArticlesView));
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
    public void NoRole_HasNothing(string permission) =>
        Assert.False(Permissions.Has(null, permission));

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
    public void VendorPermissionConstants_HaveTheDocumentedValues()
    {
        Assert.Equal("vendors.view", Permissions.VendorsView);
        Assert.Equal("vendors.manage", Permissions.VendorsManage);
    }

    [Fact]
    public void EffectivePermissions_PerRole()
    {
        Assert.Equal(
            ["categories.view", "proceedsAccounts.view", "sections.start.view", "taxRates.view", "vendors.view"],
            Permissions.For(Roles.User).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(
            [
                "categories.manage",
                "categories.view",
                "proceedsAccounts.manage",
                "proceedsAccounts.view",
                "sections.admin.view",
                "sections.articles.view",
                "sections.start.view",
                "taxRates.manage",
                "taxRates.view",
                "vendors.manage",
                "vendors.view",
            ],
            Permissions.For(Roles.Admin).Order(StringComparer.Ordinal).ToArray());
        Assert.Empty(Permissions.For(null));
    }
}
