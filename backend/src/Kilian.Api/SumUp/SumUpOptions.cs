namespace Kilian.Api.SumUp;

/// <summary>SumUp settings from the <c>SumUp</c> configuration section (env vars <c>SumUp__*</c>; the keys come from Key Vault).</summary>
public sealed class SumUpOptions
{
    public const string SectionName = "SumUp";

    /// <summary>The merchant code (<c>{mc}</c> in every path). Plain app setting.</summary>
    public string? MerchantCode { get; set; }

    /// <summary>The API key, sent as a bearer token. Container Apps secret from Key Vault (<c>sumup-api-key</c>); never logged.</summary>
    public string? ApiKey { get; set; }

    /// <summary>The affiliate app id (<c>at.kittinger.kilian</c>).</summary>
    public string? AffiliateAppId { get; set; }

    /// <summary>The affiliate key sent with every checkout. Container Apps secret from Key Vault (<c>sumup-affiliate-key</c>); never logged.</summary>
    public string? AffiliateKey { get; set; }

    /// <summary>The SumUp API base URL.</summary>
    public string BaseUrl { get; set; } = "https://api.sumup.com";

    /// <summary>
    /// Use <c>FakeSumUpClient</c> instead of the real client. <c>null</c> means "on when the E2E test-auth switch is on" (research R13).
    /// </summary>
    public bool? UseFake { get; set; }
}
