namespace Kilian.Api.CardTerminals;

/// <summary>
/// A card terminal (Kartenterminal): a paired SumUp Solo. Table <c>CardTerminals</c>. The PIN is never stored here, only the Key Vault version
/// that holds it.
/// </summary>
public sealed class CardTerminal
{
    public const int NameMaxLength = 60;

    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Trimmed, 1 to 60 characters; unique ignoring case (computed <c>NameKey</c> in the database).</summary>
    public string Name { get; set; } = "";

    /// <summary>The SumUp reader id (<c>rdr_...</c>); unique; set at pairing.</summary>
    public string ReaderId { get; set; } = "";

    /// <summary>The SumUp <c>device.identifier</c> (serial), shown to Admins.</summary>
    public string? DeviceIdentifier { get; set; }

    /// <summary><c>solo</c> or <c>virtual-solo</c> (sandbox).</summary>
    public string DeviceModel { get; set; } = "solo";

    /// <summary>True only after SumUp confirmed the settings change for <see cref="PinVersion"/>.</summary>
    public bool MenuLockActive { get; set; }

    /// <summary>The last lock failure code; <c>null</c> while active.</summary>
    public string? MenuLockError { get; set; }

    /// <summary>The Key Vault secret version holding the PIN the device has. Never the PIN.</summary>
    public string? PinVersion { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag.</summary>
    public byte[] RowVersion { get; set; } = [];
}
