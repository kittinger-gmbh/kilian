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
    public void NoRole_HasNothing(string permission) =>
        Assert.False(Permissions.Has(null, permission));

    [Fact]
    public void VendorPermissionConstants_HaveTheDocumentedValues()
    {
        Assert.Equal("vendors.view", Permissions.VendorsView);
        Assert.Equal("vendors.manage", Permissions.VendorsManage);
    }

    [Fact]
    public void EffectivePermissions_PerRole()
    {
        Assert.Equal(["sections.start.view", "vendors.view"], Permissions.For(Roles.User).Order().ToArray());
        Assert.Equal(
            [
                "sections.admin.view",
                "sections.articles.view",
                "sections.start.view",
                "vendors.manage",
                "vendors.view",
            ],
            Permissions.For(Roles.Admin).Order().ToArray());
        Assert.Empty(Permissions.For(null));
    }
}
