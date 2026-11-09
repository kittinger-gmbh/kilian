using System.Net;
using Kilian.Import.Azure;

namespace Kilian.Import.Tests.Azure;

/// <summary>The client IP for the temporary firewall rule (contracts/cli.md, research R3).</summary>
public sealed class ClientIpTests
{
    private const string Error40615 = "Client with IP address '203.0.113.7' is not allowed to access the server.";

    [Fact]
    public void OptionWinsOverTheSqlErrorAddress()
    {
        var address = ClientIp.Resolve("10.0.0.7", Error40615);

        Assert.Equal(IPAddress.Parse("10.0.0.7"), address);
    }

    [Fact]
    public void AddressIsParsedFromSqlError40615()
    {
        var address = ClientIp.Resolve(null, Error40615);

        Assert.Equal(IPAddress.Parse("203.0.113.7"), address);
    }

    [Fact]
    public void Ipv6AddressIsParsedFromSqlError40615()
    {
        var address = ClientIp.Resolve(null, "Client with IP address '2001:db8::1' is not allowed to access the server.");

        Assert.Equal(IPAddress.Parse("2001:db8::1"), address);
    }

    [Fact]
    public void UnrelatedSqlErrorGivesNoAddress()
    {
        Assert.Null(ClientIp.Resolve(null, "Login failed for user 'kilian'."));
    }

    [Fact]
    public void NoOptionAndNoErrorGivesNoAddress()
    {
        Assert.Null(ClientIp.Resolve(null, null));
    }

    [Fact]
    public void MissingAddressAsksForTheOption()
    {
        Assert.Contains("--client-ip", ClientIp.MissingMessage);
    }
}
