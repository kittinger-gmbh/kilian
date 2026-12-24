using Kilian.Api.Auth;

namespace Kilian.Api.UnitTests.Auth;

/// <summary>
/// Feature 012 (T005): fiscalization (<c>fiscal.manage</c>) and the company profile (<c>companyProfile.manage</c>) are Admin only. Written
/// before the permissions exist: these tests fail until both are added to <see cref="Permissions"/>. Point of sale and feature 011's printer
/// permissions stay as they are.
/// </summary>
public sealed class FiscalPermissionTests
{
    // The Admin's effective list, not Has: Has returns true for any permission string when the role is Admin.
    [Theory]
    [InlineData("fiscal.manage")]
    [InlineData("companyProfile.manage")]
    public void Admin_HasTheFiscalPermissions(string permission) =>
        Assert.Contains(permission, Permissions.For(Roles.Admin));

    [Theory]
    [InlineData("fiscal.manage")]
    [InlineData("companyProfile.manage")]
    public void User_CannotManageFiscalisationOrTheCompanyProfile(string permission) =>
        Assert.False(Permissions.Has(Roles.User, permission));

    [Theory]
    [InlineData("fiscal.manage")]
    [InlineData("companyProfile.manage")]
    public void NoRole_HasNoFiscalPermissions(string permission) =>
        Assert.False(Permissions.Has(null, permission));

    [Theory]
    [InlineData("fiscal.manage")]
    [InlineData("companyProfile.manage")]
    public void FiscalPermissions_AreInAllAndNotInUserGrants(string permission)
    {
        Assert.Contains(permission, Permissions.All);
        Assert.DoesNotContain(permission, Permissions.UserGrants);
    }

    [Theory]
    [InlineData("pos.sell")]
    [InlineData("registers.view")]
    [InlineData("printers.view")]
    [InlineData("printers.queue.clear")]
    public void User_KeepsThePointOfSaleAndPrinterGrants(string permission) =>
        Assert.True(Permissions.Has(Roles.User, permission));

    [Theory]
    [InlineData("printers.manage")]
    [InlineData("registers.manage")]
    public void User_StillCannotManagePrintersOrRegisters(string permission) =>
        Assert.False(Permissions.Has(Roles.User, permission));

    [Fact]
    public void UnknownFiscalPermission_IsDeniedForUserAndNoRole()
    {
        Assert.False(Permissions.Has(Roles.User, "fiscal.refund"));
        Assert.False(Permissions.Has(null, "fiscal.refund"));
    }
}
