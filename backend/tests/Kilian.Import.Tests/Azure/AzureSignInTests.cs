using Kilian.Import.Azure;

namespace Kilian.Import.Tests.Azure;

/// <summary>The sign-in rules of the Azure path (FR-020a, contracts/cli.md): the target string carries no credentials.</summary>
public sealed class AzureSignInTests
{
    [Fact]
    public void ConnectionStringWithoutCredentialsIsAccepted()
    {
        var refusal = AzureSignIn.CredentialRefusal("Server=tcp:kilian.database.windows.net;Database=kilian;Encrypt=True");

        Assert.Null(refusal);
    }

    [Theory]
    [InlineData("Server=tcp:kilian.database.windows.net;Database=kilian;User ID=maintainer;Encrypt=True")]
    [InlineData("Server=tcp:kilian.database.windows.net;Database=kilian;Password=s3cret;Encrypt=True")]
    [InlineData("Server=tcp:kilian.database.windows.net;Database=kilian;Authentication=Active Directory Default;Encrypt=True")]
    [InlineData("Server=tcp:kilian.database.windows.net;Database=kilian;uid=maintainer;pwd=s3cret")]
    public void ConnectionStringWithCredentialsIsRefusedWithoutEchoingIt(string connectionString)
    {
        var refusal = AzureSignIn.CredentialRefusal(connectionString);

        Assert.NotNull(refusal);
        Assert.DoesNotContain("s3cret", refusal);
        Assert.DoesNotContain("maintainer", refusal);
        Assert.DoesNotContain("kilian.database.windows.net", refusal);
    }

    [Fact]
    public void UnreadableConnectionStringIsRefusedWithoutEchoingIt()
    {
        var refusal = AzureSignIn.CredentialRefusal("Server=tcp:kilian;Password='unterminated;s3cret");

        Assert.NotNull(refusal);
        Assert.DoesNotContain("s3cret", refusal);
    }

    [Fact]
    public void DeviceCodeMessageIsGerman()
    {
        var message = AzureSignIn.DeviceCodeMessage("https://microsoft.com/devicelogin", "ABC123DEF");

        Assert.Equal("Melde dich unter https://microsoft.com/devicelogin mit dem Code ABC123DEF an", message);
    }
}
