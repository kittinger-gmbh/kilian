namespace Kilian.Api.CardTerminals;

/// <summary>Options of the card terminals, section <c>CardTerminals</c>.</summary>
public sealed class CardTerminalsOptions
{
    public const string SectionName = "CardTerminals";

    /// <summary>The value of <see cref="PinStore"/> that selects <see cref="InMemoryPinStore"/>.</summary>
    public const string InMemory = "InMemory";

    /// <summary>The Key Vault address, for example <c>https://kv-kilian-dev.vault.azure.net/</c>.</summary>
    public string? KeyVaultUri { get; set; }

    /// <summary><c>InMemory</c> for local runs and tests; otherwise the Key Vault is used. Test auth selects the in-memory store too.</summary>
    public string? PinStore { get; set; }
}
