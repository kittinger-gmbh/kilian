using System.Text;
using System.Text.Json;

namespace Kilian.Import.Azure;

/// <summary>Reads the signed-in user from the claims of an access token (<c>oid</c>, <c>tid</c>, <c>upn</c> or <c>preferred_username</c>).</summary>
public static class EntraIdentity
{
    /// <summary>
    /// Takes the identity out of the payload of a JWT. The signature is not checked: the token comes straight from the credential and is
    /// only read, never trusted for access decisions. Returns null when a claim is missing or the token is not a JWT.
    /// </summary>
    /// <param name="token">The access token.</param>
    public static EntraAdmin? FromToken(string token)
    {
        var parts = token.Split('.');
        if (parts.Length < 2)
        {
            return null;
        }

        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
            using var document = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
            var root = document.RootElement;

            var login = Claim(root, "upn") ?? Claim(root, "preferred_username") ?? Claim(root, "unique_name") ?? Claim(root, "email");
            if (login is null
                || !Guid.TryParse(Claim(root, "oid"), out var objectId)
                || !Guid.TryParse(Claim(root, "tid"), out var tenantId))
            {
                return null;
            }

            return new EntraAdmin(login, objectId, tenantId);
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            return null;
        }
    }

    private static string? Claim(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object
        && root.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
        && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()
            : null;
}
