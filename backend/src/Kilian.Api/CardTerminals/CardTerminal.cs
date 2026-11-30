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

    /// <summary>SumUp's sandbox simulator (<see cref="DeviceModel"/>), see <see cref="ReportsReliableStatus"/>.</summary>
    public const string VirtualSoloModel = "virtual-solo";

    /// <summary>
    /// False for Virtual Solo: it reports OFFLINE through SumUp's status endpoint even while its page is open (dev, 2026-11-30;
    /// not documented by SumUp). For it the status is not trusted and the checkout decides (SumUp refuses an offline device with
    /// READER_OFFLINE). Maintainer decision 2026-11-30; real Solo devices keep the status rule.
    /// </summary>
    public bool ReportsReliableStatus => DeviceModel != VirtualSoloModel;

    /// <summary>True only after SumUp confirmed the settings change for <see cref="PinVersion"/>.</summary>
    public bool MenuLockActive { get; set; }

    /// <summary>The last lock failure code; <c>null</c> while active.</summary>
    public string? MenuLockError { get; set; }

    /// <summary>The <see cref="MenuLockError"/> SumUp gives for a device that cannot have a menu lock (e.g. Virtual Solo).</summary>
    public const string LockUnsupportedModel = "unsupportedModel";

    /// <summary>
    /// The terminal may take payments as far as the menu lock goes: the lock is on, or the device model cannot have one
    /// (maintainer decision 2026-11-29). Any other lock failure keeps the terminal blocked.
    /// </summary>
    public bool MenuLockSatisfied => MenuLockActive || MenuLockError == LockUnsupportedModel;

    /// <summary>The Key Vault secret version holding the PIN the device has. Never the PIN.</summary>
    public string? PinVersion { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag.</summary>
    public byte[] RowVersion { get; set; } = [];
}
