using System.Text;
using System.Text.Json;
using Kilian.Import.Azure;

namespace Kilian.Import.Tests.Azure;

/// <summary>The signed-in user is read from the claims of the access token.</summary>
public sealed class EntraIdentityTests
{
    private const string Oid = "22222222-2222-2222-2222-222222222222";
    private const string Tid = "11111111-1111-1111-1111-111111111111";

    private static string Token(object claims)
    {
        static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return Encode(Encoding.UTF8.GetBytes("""{"alg":"none"}""")) + "." + Encode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(claims))) + ".sig";
    }

    [Fact]
    public void UpnObjectIdAndTenantAreRead()
    {
        var user = EntraIdentity.FromToken(Token(new { oid = Oid, tid = Tid, upn = "bene@example.org", preferred_username = "other@example.org" }));

        Assert.Equal(new EntraAdmin("bene@example.org", Guid.Parse(Oid), Guid.Parse(Tid)), user);
    }

    [Fact]
    public void PreferredUsernameIsUsedWithoutUpn()
    {
        var user = EntraIdentity.FromToken(Token(new { oid = Oid, tid = Tid, preferred_username = "gast_example.org#EXT#@tenant.onmicrosoft.com" }));

        Assert.Equal("gast_example.org#EXT#@tenant.onmicrosoft.com", user?.Login);
    }

    [Theory]
    [InlineData("""{"tid":"11111111-1111-1111-1111-111111111111","upn":"a@b.c"}""")]
    [InlineData("""{"oid":"22222222-2222-2222-2222-222222222222","upn":"a@b.c"}""")]
    [InlineData("""{"oid":"22222222-2222-2222-2222-222222222222","tid":"11111111-1111-1111-1111-111111111111"}""")]
    [InlineData("""{"oid":"nicht-guid","tid":"11111111-1111-1111-1111-111111111111","upn":"a@b.c"}""")]
    public void MissingOrBrokenClaimsGiveNull(string claimsJson)
    {
        var token = "e30." + Convert.ToBase64String(Encoding.UTF8.GetBytes(claimsJson)).TrimEnd('=') + ".sig";

        Assert.Null(EntraIdentity.FromToken(token));
    }

    [Theory]
    [InlineData("")]
    [InlineData("kein-jwt")]
    [InlineData("a.%%%.c")]
    public void NoJwtGivesNull(string token) => Assert.Null(EntraIdentity.FromToken(token));
}
