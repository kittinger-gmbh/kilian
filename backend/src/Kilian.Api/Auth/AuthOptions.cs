namespace Kilian.Api.Auth;

/// <summary>Entra ID settings from the <c>Auth</c> configuration section (env vars <c>Auth__TenantId</c>, <c>Auth__ClientId</c>).</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";
    public const string ScopeName = "access_as_user";

    public string? TenantId { get; set; }

    public string? ClientId { get; set; }

    public string Authority => $"https://login.microsoftonline.com/{TenantId}/v2.0";

    public string MetadataUrl => $"{Authority}/.well-known/openid-configuration";

    public string ApiScope => $"api://{ClientId}/{ScopeName}";

    /// <summary>Checks that both ids are present GUIDs. The message is English and safe for logs.</summary>
    public bool TryValidate(out string error)
    {
        var problems = new List<string>();
        if (!Guid.TryParse(TenantId, out _))
        {
            problems.Add($"{SectionName}:TenantId (env {SectionName}__TenantId) must be set to a GUID");
        }

        if (!Guid.TryParse(ClientId, out _))
        {
            problems.Add($"{SectionName}:ClientId (env {SectionName}__ClientId) must be set to a GUID");
        }

        error = string.Join("; ", problems);
        return problems.Count == 0;
    }
}
